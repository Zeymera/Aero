using System.Globalization;
using Aero.TextMessageParser.Application.Persistence;
using Aero.TextMessageParser.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Aero.TextMessageParser.Application.Services;

/// <param name="Deleted">Text messages deleted, each with its errors and events.</param>
/// <param name="HeldForUnpublishedEvents">Text messages old enough to go that stay because an event is not published yet.</param>
public sealed record TextMessagePurgeResult(int Deleted, int HeldForUnpublishedEvents);

/// <summary>
/// Deletes the text messages of one tenant that are older than <see cref="MessageRetentionOptions.Days"/>. Errors and events
/// go with their message (cascade); no other table of the parser holds message text or passenger data.
/// </summary>
/// <remarks>
/// A message stays, however old, while
/// <list type="bullet">
/// <item>it waits to be processed (NOT_PROCESSED or PROCESSING);</item>
/// <item>one of its events is still to be published (the same events <see cref="TextMessageConsumption"/> waits for);</item>
/// <item>it was received again within the duplicate window, so that the next resend is still recognised;</item>
/// <item>it holds the last FOM or FCM event of a flight that is still open, whose destinations the next BCM of the flight
/// carries on (<see cref="ParsedFlightWriter"/>).</item>
/// </list>
/// </remarks>
public sealed class TextMessagePurge(
    ITextMessageParserDbContext db,
    IOptions<MessageRetentionOptions> retention,
    IOptions<DuplicateDetectionOptions> duplicates)
{
    public const int BatchSize = 1000;

    public async Task<TextMessagePurgeResult> PurgeAsync(DateTime nowUtc, CancellationToken cancellationToken)
    {
        var receivedBefore = nowUtc.AddDays(-retention.Value.Days);
        var lastReceivedBefore = nowUtc - duplicates.Value.Window;
        // A flight date has no year. It is local to the airport (west of UTC it is still "today" there when UTC is a day further), so
        // the open dates run from yesterday on, as far ahead as messages are kept.
        var today = DateOnly.FromDateTime(nowUtc);
        var openDates = Enumerable.Range(-1, retention.Value.Days + 2)
            .Select(offset => today.AddDays(offset).ToString("ddMMM", CultureInfo.InvariantCulture).ToUpperInvariant())
            .Distinct().ToList();

        var old = db.TextMessages.Where(m => m.ReceivedAtUtc < receivedBefore
            && (m.Status == TextMessageStatus.Processed || m.Status == TextMessageStatus.Error));

        var deletable = old.Where(m => m.LastReceivedAt < lastReceivedBefore
            && !db.DepartureBaggageEvents.Any(e => e.TextMessageId == m.Id && (e.Applied || e.MessageType == Consts.BPM) && !e.IsConsumed)
            && !db.DepartureFlightEvents.Any(e => e.TextMessageId == m.Id && e.Applied && !e.IsConsumed)
            && !db.ArrivalBaggageEvents.Any(e => e.TextMessageId == m.Id && (e.Applied || e.MessageType == Consts.BPM) && !e.IsConsumed)
            && !db.DepartureFlightEvents.Any(e => e.TextMessageId == m.Id
                && (e.MessageType == Consts.FOM || e.MessageType == Consts.FCM)
                && openDates.Contains(e.FlightDate)
                && !db.DepartureFlightEvents.Any(later => later.Id > e.Id
                    && (later.MessageType == Consts.FOM || later.MessageType == Consts.FCM)
                    && later.AirlineCode == e.AirlineCode && later.FlightNumber == e.FlightNumber
                    && later.FlightDate == e.FlightDate && later.Airport == e.Airport)));

        // In batches, so that a first run over a long history is not one huge transaction.
        var deleted = 0;
        int batch;
        do
        {
            batch = await deletable.OrderBy(m => m.Id).Take(BatchSize).ExecuteDeleteAsync(cancellationToken);
            deleted += batch;
        }
        while (batch == BatchSize);

        var held = await old.CountAsync(m =>
            db.DepartureBaggageEvents.Any(e => e.TextMessageId == m.Id && (e.Applied || e.MessageType == Consts.BPM) && !e.IsConsumed)
            || db.DepartureFlightEvents.Any(e => e.TextMessageId == m.Id && e.Applied && !e.IsConsumed)
            || db.ArrivalBaggageEvents.Any(e => e.TextMessageId == m.Id && (e.Applied || e.MessageType == Consts.BPM) && !e.IsConsumed),
            cancellationToken);

        return new TextMessagePurgeResult(deleted, held);
    }
}

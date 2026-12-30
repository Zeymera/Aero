using Aero.Flight.Application.OpsFlights.Commands;
using Aero.Flight.Application.OpsFlights.InboundProcessors;
using Aero.Flight.Domain.Ops;
using Microsoft.Extensions.Logging;

namespace Aero.Flight.Tests;

public class InboundCreateRejectedTests
{
    private const string _arrival = """{"flightNumber":"TK 100","airlineCode":"TK","sta":"2026-12-02T10:00:00Z","originAirportCode":"LHR","flightTypeCode":"J"}""";
    private const string _departure = """{"flightNumber":"TK 101","airlineCode":"TK","std":"2026-12-02T10:00:00Z","destinationAirportCode":"LHR","flightTypeCode":"J"}""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class Rejects(CreateFlightOutcome outcome) : IFlightCreationService
    {
        public Task<(CreateFlightOutcome Outcome, ArrivalFlight? Flight)> CreateArrivalAsync(ArrivalFlightCreationInput input, CancellationToken ct) =>
            Task.FromResult((outcome, (ArrivalFlight?)null));

        public Task<(CreateFlightOutcome Outcome, DepartureFlight? Flight)> CreateDepartureAsync(DepartureFlightCreationInput input, CancellationToken ct) =>
            Task.FromResult((outcome, (DepartureFlight?)null));
    }

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<(LogLevel Level, string Text)> Entries { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception)));
    }

    [Theory(DisplayName = "A flight the create rejects is logged as a warning; a created one is not")]
    [InlineData(CreateFlightOutcome.DuplicateFlight, 1)]
    [InlineData(CreateFlightOutcome.Created, 0)]
    public async Task Rejected_create_is_logged(CreateFlightOutcome outcome, int warnings)
    {
        var arrivalLog = new CapturingLogger<ArrivalFlightCreatedProcessor>();
        var departureLog = new CapturingLogger<DepartureFlightCreatedProcessor>();

        await new ArrivalFlightCreatedProcessor(null!, new Rejects(outcome), arrivalLog).ProcessAsync(_arrival, Ct);
        await new DepartureFlightCreatedProcessor(null!, new Rejects(outcome), departureLog).ProcessAsync(_departure, Ct);

        foreach (var (entries, number) in new[] { (arrivalLog.Entries, "TK 100"), (departureLog.Entries, "TK 101") })
        {
            Assert.Equal(warnings, entries.Count);
            Assert.All(entries, e =>
            {
                Assert.Equal(LogLevel.Warning, e.Level);
                Assert.Contains(number, e.Text);
                Assert.Contains("DuplicateFlight", e.Text);
            });
        }
    }

    private sealed class Counting : IFlightCreationService
    {
        public int Calls { get; private set; }

        public Task<(CreateFlightOutcome Outcome, ArrivalFlight? Flight)> CreateArrivalAsync(ArrivalFlightCreationInput input, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult((CreateFlightOutcome.Created, (ArrivalFlight?)null));
        }

        public Task<(CreateFlightOutcome Outcome, DepartureFlight? Flight)> CreateDepartureAsync(DepartureFlightCreationInput input, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult((CreateFlightOutcome.Created, (DepartureFlight?)null));
        }
    }

    [Theory(DisplayName = "A create message with a flight number that breaks the rule is ignored with a warning")]
    [InlineData("Y 75201")]
    [InlineData("Y75201")]
    [InlineData("100")]
    public async Task A_rule_breaking_flight_number_is_ignored_with_a_warning(string number)
    {
        var creation = new Counting();
        var arrivalLog = new CapturingLogger<ArrivalFlightCreatedProcessor>();
        var departureLog = new CapturingLogger<DepartureFlightCreatedProcessor>();

        await new ArrivalFlightCreatedProcessor(null!, creation, arrivalLog).ProcessAsync(_arrival.Replace("TK 100", number), Ct);
        await new DepartureFlightCreatedProcessor(null!, creation, departureLog).ProcessAsync(_departure.Replace("TK 101", number), Ct);

        Assert.Equal(0, creation.Calls);
        Assert.All([arrivalLog.Entries, departureLog.Entries], entries =>
        {
            var entry = Assert.Single(entries);
            Assert.Equal(LogLevel.Warning, entry.Level);
            Assert.Contains("not valid", entry.Text);
        });
    }

    [Fact(DisplayName = "A rule-breaking code share number ignores the whole create message")]
    public async Task A_rule_breaking_code_share_number_is_ignored()
    {
        var creation = new Counting();
        var log = new CapturingLogger<ArrivalFlightCreatedProcessor>();
        var payload = _arrival.Replace("\"flightTypeCode\":\"J\"", "\"flightTypeCode\":\"J\",\"codeshares\":[{\"airlineCode\":\"LH\",\"flightNumber\":\"L 900\"}]");

        await new ArrivalFlightCreatedProcessor(null!, creation, log).ProcessAsync(payload, Ct);

        Assert.Equal(0, creation.Calls);
        Assert.Single(log.Entries);
    }

    [Fact(DisplayName = "A valid flight number goes on to the create")]
    public async Task A_valid_flight_number_is_created()
    {
        var creation = new Counting();

        await new ArrivalFlightCreatedProcessor(null!, creation, new CapturingLogger<ArrivalFlightCreatedProcessor>()).ProcessAsync(_arrival, Ct);

        Assert.Equal(1, creation.Calls);
    }
}

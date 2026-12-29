using Aero.Flight.Application.Rules;
using Aero.Flight.Domain.Metadatas;
using Aero.Flight.Domain.Ops;
using Aero.Flight.Domain.Rules;
using Microsoft.Extensions.Logging;

namespace Aero.Flight.Tests;

public class RuleStatusActionTests
{
    private static readonly FlightRuleFieldCatalog _catalog = new();
    private static readonly DateTimeOffset _std = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);
    private static readonly ResourceDefaults _defaults = new(new Dictionary<string, string>(), new Dictionary<string, string?>());

    private static Rule RuleSetting(string status)
    {
        var rule = Rule.Create("r", null, [RuleTrigger.FlightUpdated], isEnabled: true, stopOnMatch: false);
        rule.AddAction(RuleActionType.SetField, FlightRuleFieldCatalog.StatusKey, status, null, 0);
        rule.AddAction(RuleActionType.SetField, "Comment", "still applied", null, 1);
        return rule;
    }

    private static ArrivalFlight Arrival(string status)
    {
        var flight = ArrivalFlight.Create("TK", "102", _std, "LHR", "I");
        flight.FlightUpdateStatus(status);
        return flight;
    }

    [Fact]
    public void An_allowed_status_is_set()
    {
        var flight = Arrival(FlightStatusCodes.Scheduled);

        RuleEvaluator.Apply([RuleSetting(FlightStatusCodes.Estimated)], flight, _catalog, _defaults);

        Assert.Equal(FlightStatusCodes.Estimated, flight.Status);
        Assert.Equal("still applied", flight.Comment);
    }

    [Fact]
    public void A_forbidden_status_is_skipped_with_a_warning_and_the_other_actions_still_run()
    {
        var flight = Arrival(FlightStatusCodes.Airborne);
        var logger = new CapturingLogger();

        RuleEvaluator.Apply([RuleSetting(FlightStatusCodes.Cancelled)], flight, _catalog, _defaults, logger);

        Assert.Equal(FlightStatusCodes.Airborne, flight.Status);
        Assert.Equal("still applied", flight.Comment);
        Assert.Equal([LogLevel.Warning], logger.Levels);
    }

    [Theory]
    [InlineData(FlightStatusCodes.Completed)]
    [InlineData(FlightStatusCodes.Cancelled)]
    [InlineData(FlightStatusCodes.Diverted)]
    public void A_rule_never_sets_invoiced(string from)
    {
        var flight = Arrival(from);
        var logger = new CapturingLogger();

        RuleEvaluator.Apply([RuleSetting(FlightStatusCodes.Invoiced)], flight, _catalog, _defaults, logger);

        Assert.Equal(from, flight.Status);
        Assert.Equal("still applied", flight.Comment);
        Assert.Single(logger.Levels);
    }

    [Fact]
    public void A_status_that_does_not_exist_is_skipped()
    {
        var flight = Arrival(FlightStatusCodes.Scheduled);

        RuleEvaluator.Apply([RuleSetting("XXX")], flight, _catalog, _defaults);

        Assert.Equal(FlightStatusCodes.Scheduled, flight.Status);
    }

    [Fact]
    public void A_departure_follows_its_own_path()
    {
        var departure = DepartureFlight.Create("TK", "101", _std, "LHR", "I");

        RuleEvaluator.Apply([RuleSetting(FlightStatusCodes.Diverted)], departure, _catalog, _defaults);

        Assert.Equal(FlightStatusCodes.Scheduled, departure.Status);
    }

    private sealed class CapturingLogger : ILogger
    {
        public List<LogLevel> Levels { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Levels.Add(logLevel);
    }
}

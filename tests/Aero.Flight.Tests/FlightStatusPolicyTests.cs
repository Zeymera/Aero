using Aero.Flight.Domain.Identity;
using Aero.Flight.Domain.Metadatas;
using Aero.Flight.Web.Services.Flights;

namespace Aero.Flight.Tests;

public class FlightStatusPolicyTests
{
    private static readonly StatusRights _user = StatusRights.None;
    private static readonly StatusRights _billing = new(Invoice: true, ReverseInvoice: false);
    private static readonly StatusRights _billingSystem = new(Invoice: true, ReverseInvoice: true);

    private static readonly string[] _statuses = ["SKD", "EST", "AIR", "LND", "ONB", "OFB", "COM", "CNL", "DIV", "INV"];

    private static bool Allowed(bool arrival, string from, string to, StatusRights rights) =>
        FlightStatusPolicy.Check(arrival, from, to, rights).IsAllowed;

    [Theory]
    [InlineData("SKD", "EST")]
    [InlineData("SKD", "AIR")]
    [InlineData("SKD", "LND")]
    [InlineData("SKD", "ONB")]
    [InlineData("EST", "LND")]
    [InlineData("AIR", "ONB")]
    [InlineData("LND", "ONB")]
    public void An_arrival_moves_forward_and_may_skip_steps(string from, string to) => Assert.True(Allowed(true, from, to, _user));

    [Theory]
    [InlineData("SKD", "EST")]
    [InlineData("SKD", "OFB")]
    [InlineData("SKD", "AIR")]
    [InlineData("EST", "AIR")]
    [InlineData("OFB", "AIR")]
    public void A_departure_moves_forward_and_may_skip_steps(string from, string to) => Assert.True(Allowed(false, from, to, _user));

    [Theory]
    [InlineData("EST", "SKD")]
    [InlineData("AIR", "EST")]
    [InlineData("LND", "AIR")]
    [InlineData("ONB", "LND")]
    public void An_arrival_may_go_back_one_step(string from, string to) => Assert.True(Allowed(true, from, to, _user));

    [Theory]
    [InlineData("EST", "SKD")]
    [InlineData("OFB", "EST")]
    [InlineData("AIR", "OFB")]
    public void A_departure_may_go_back_one_step(string from, string to) => Assert.True(Allowed(false, from, to, _user));

    [Theory]
    [InlineData("AIR", "SKD")]
    [InlineData("LND", "EST")]
    [InlineData("ONB", "AIR")]
    [InlineData("ONB", "SKD")]
    public void An_arrival_may_not_go_back_two_steps(string from, string to) => Assert.False(Allowed(true, from, to, _user));

    [Theory]
    [InlineData("OFB", "SKD")]
    [InlineData("AIR", "EST")]
    [InlineData("AIR", "SKD")]
    public void A_departure_may_not_go_back_two_steps(string from, string to) => Assert.False(Allowed(false, from, to, _user));

    [Theory]
    [InlineData(true, "LND")]
    [InlineData(true, "ONB")]
    [InlineData(true, "DIV")]
    [InlineData(false, "AIR")]
    public void Completing_is_allowed_from_the_last_steps(bool arrival, string from) => Assert.True(Allowed(arrival, from, "COM", _user));

    [Theory]
    [InlineData(true, "SKD")]
    [InlineData(true, "EST")]
    [InlineData(true, "AIR")]
    [InlineData(true, "CNL")]
    [InlineData(false, "SKD")]
    [InlineData(false, "EST")]
    [InlineData(false, "OFB")]
    [InlineData(false, "CNL")]
    public void Completing_is_refused_from_any_other_status(bool arrival, string from) => Assert.False(Allowed(arrival, from, "COM", _user));

    [Theory]
    [InlineData(true, "SKD")]
    [InlineData(true, "EST")]
    [InlineData(false, "SKD")]
    [InlineData(false, "EST")]
    public void Cancelling_is_allowed_before_the_flight_has_started(bool arrival, string from) => Assert.True(Allowed(arrival, from, "CNL", _user));

    [Theory]
    [InlineData(true, "AIR")]
    [InlineData(true, "LND")]
    [InlineData(true, "ONB")]
    [InlineData(true, "COM")]
    [InlineData(true, "DIV")]
    [InlineData(false, "OFB")]
    [InlineData(false, "AIR")]
    [InlineData(false, "COM")]
    public void Cancelling_is_refused_once_the_flight_has_started(bool arrival, string from)
    {
        Assert.False(Allowed(arrival, from, "CNL", _user));
        Assert.False(Allowed(arrival, from, "CNL", _billingSystem));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_cancelled_flight_can_only_go_back_to_scheduled(bool arrival)
    {
        Assert.True(Allowed(arrival, "CNL", "SKD", _user));
        Assert.All(_statuses.Where(s => s is not ("SKD" or "CNL" or "INV")), to => Assert.False(Allowed(arrival, "CNL", to, _user), to));
    }

    [Theory]
    [InlineData("SKD")]
    [InlineData("EST")]
    [InlineData("AIR")]
    public void An_arrival_that_has_not_landed_can_be_diverted(string from) => Assert.True(Allowed(true, from, "DIV", _user));

    [Theory]
    [InlineData("LND")]
    [InlineData("ONB")]
    [InlineData("COM")]
    [InlineData("CNL")]
    public void An_arrival_that_has_landed_cannot_be_diverted(string from) => Assert.False(Allowed(true, from, "DIV", _user));

    [Theory]
    [InlineData("SKD")]
    [InlineData("EST")]
    [InlineData("OFB")]
    [InlineData("AIR")]
    public void A_departure_is_never_diverted(string from) => Assert.False(Allowed(false, from, "DIV", _user));

    [Fact]
    public void A_diverted_arrival_goes_back_to_airborne_or_completes_and_nothing_else()
    {
        Assert.Equal(["AIR", "COM"], FlightStatusPolicy.AllowedNext(true, "DIV", _user));
        Assert.Equal(["AIR", "COM", "INV"], FlightStatusPolicy.AllowedNext(true, "DIV", _billing));
    }

    [Fact]
    public void A_completed_flight_goes_nowhere_but_invoiced_and_only_with_the_billing_permission()
    {
        foreach (var arrival in new[] { true, false })
        {
            Assert.Empty(FlightStatusPolicy.AllowedNext(arrival, "COM", _user));
            Assert.Equal(["INV"], FlightStatusPolicy.AllowedNext(arrival, "COM", _billing));
        }
    }

    [Theory]
    [InlineData("COM")]
    [InlineData("CNL")]
    [InlineData("DIV")]
    public void Invoicing_needs_the_billing_permission(string from)
    {
        Assert.False(Allowed(true, from, "INV", _user));
        Assert.True(Allowed(true, from, "INV", _billing));
        Assert.True(Allowed(true, from, "INV", _billingSystem));
    }

    [Theory]
    [InlineData("SKD")]
    [InlineData("EST")]
    [InlineData("AIR")]
    [InlineData("LND")]
    [InlineData("ONB")]
    public void Invoicing_is_refused_from_a_flight_that_is_not_finished_even_with_the_permission(string from) =>
        Assert.False(Allowed(true, from, "INV", _billingSystem));

    [Fact]
    public void A_normal_user_and_an_invoicing_user_can_never_leave_invoiced()
    {
        foreach (var rights in new[] { _user, _billing })
            foreach (var arrival in new[] { true, false })
            {
                Assert.Empty(FlightStatusPolicy.AllowedNext(arrival, "INV", rights));
                Assert.All(_statuses.Where(s => s != "INV"), to => Assert.False(Allowed(arrival, "INV", to, rights), to));
            }
    }

    [Fact]
    public void Only_the_billing_system_sets_invoiced_back_and_only_to_completed()
    {
        foreach (var arrival in new[] { true, false })
        {
            Assert.Equal(["COM"], FlightStatusPolicy.AllowedNext(arrival, "INV", _billingSystem));
            Assert.All(_statuses.Where(s => s is not ("INV" or "COM")), to => Assert.False(Allowed(arrival, "INV", to, _billingSystem), to));
        }

        Assert.False(Allowed(true, "INV", "COM", _billing));
        Assert.True(Allowed(true, "INV", "COM", new StatusRights(false, true)));
    }

    [Fact]
    public void The_same_status_is_a_no_op_that_is_always_allowed()
    {
        foreach (var arrival in new[] { true, false })
            Assert.All(_statuses, status => Assert.True(Allowed(arrival, status, status, _user), status));
    }

    [Fact]
    public void A_status_that_is_not_on_the_direction_path_is_refused()
    {
        Assert.False(Allowed(true, "SKD", "OFB", _user));
        Assert.False(Allowed(false, "SKD", "LND", _user));
        Assert.False(Allowed(false, "AIR", "ONB", _user));
        Assert.False(Allowed(true, "SKD", "XXX", _user));
        Assert.False(Allowed(true, "SKD", "", _user));
    }

    [Fact]
    public void A_flight_already_off_the_table_can_still_move_to_a_step_of_its_path()
    {
        Assert.True(Allowed(false, "LND", "AIR", _user));
        Assert.True(Allowed(false, "ONB", "SKD", _user));
        Assert.False(Allowed(false, "LND", "COM", _user));
    }

    [Fact]
    public void The_refusal_names_the_change_and_the_allowed_next_statuses()
    {
        var decision = FlightStatusPolicy.Check(true, "AIR", "CNL", _user);

        Assert.False(decision.IsAllowed);
        Assert.Contains("AIR cannot change to CNL for an arrival", decision.Reason);
        Assert.Contains("Allowed next statuses: EST, LND, ONB, DIV.", decision.Reason);
    }

    [Fact]
    public void Every_listed_next_status_passes_the_check_and_every_other_one_fails()
    {
        foreach (var arrival in new[] { true, false })
            foreach (var rights in new[] { _user, _billing, _billingSystem })
                foreach (var from in _statuses)
                {
                    var next = FlightStatusPolicy.AllowedNext(arrival, from, rights);
                    foreach (var to in _statuses.Where(s => s != from))
                        Assert.Equal(next.Contains(to), Allowed(arrival, from, to, rights));
                }
    }

    [Fact]
    public void The_next_statuses_from_scheduled_match_the_documented_examples()
    {
        Assert.Equal(["EST", "AIR", "LND", "ONB", "CNL", "DIV"], FlightStatusPolicy.AllowedNext(true, "SKD", _user));
        Assert.Equal(["EST", "OFB", "AIR", "CNL"], FlightStatusPolicy.AllowedNext(false, "SKD", _user));
    }

    // The screens offer exactly the policy's choices, the current status included, and nothing the user may not pick.
    [Fact]
    public void The_picker_hides_invoiced_from_a_user_without_the_billing_permission()
    {
        IReadOnlySet<string> normal = new HashSet<string> { FlightPermissions.FlightView, FlightPermissions.FlightUpdate };
        IReadOnlySet<string> billing = new HashSet<string> { FlightPermissions.FlightView, FlightPermissions.FlightUpdate, FlightPermissions.FlightInvoice };

        Assert.DoesNotContain("INV", FlightStatusChoices.Codes(true, "COM", normal));
        Assert.Equal(["COM"], FlightStatusChoices.Codes(true, "COM", normal));
        Assert.Equal(["COM", "INV"], FlightStatusChoices.Codes(true, "COM", billing));
        Assert.Equal(["INV"], FlightStatusChoices.Codes(true, "INV", billing));
    }

    [Fact]
    public void The_picker_offers_only_the_next_statuses_for_the_direction()
    {
        IReadOnlySet<string> normal = new HashSet<string> { FlightPermissions.FlightUpdate };

        Assert.Equal(["SKD", "EST", "AIR", "LND", "ONB", "CNL", "DIV"], FlightStatusChoices.Codes(true, "SKD", normal));
        Assert.Equal(["SKD", "EST", "OFB", "AIR", "CNL"], FlightStatusChoices.Codes(false, "SKD", normal));
        Assert.Equal(["SKD", "EST", "OFB", "AIR", "CNL"], FlightStatusChoices.Codes(false, "EST", normal));
        Assert.Equal(["SKD"], FlightStatusChoices.Codes(true, "CNL", normal).Where(s => s != "CNL"));
    }
}

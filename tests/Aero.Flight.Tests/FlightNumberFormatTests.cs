extern alias web;
using Aero.Flight.Application.OpsFlights;
using Aero.Flight.Application.OpsFlights.CodeShares;
using Aero.Flight.Application.OpsFlights.Validators;
using Aero.Flight.Application.SeasonalFlightSchedules.Validators;
using Aero.Flight.Contracts.Requests.Flights;
using Aero.Flight.Contracts.SeasonalFlightSchedules;
using WebFormat = web::Aero.Flight.Web.Services.Flights.FlightNumberFormat;

namespace Aero.Flight.Tests;

public class FlightNumberFormatTests
{
    private static readonly DateTimeOffset _time = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);

    public static TheoryData<string> Valid =>
    [
        "TK 2563", "TK2563", "tk 2563", "TUR 1234", "TUR12345", "SXS45862", "U2 1234", "9W 123", "9W123", "G3 7", "TK 1",
    ];

    public static TheoryData<string> Invalid =>
    [
        "Y 75201", "Y75201", "Y 1", "X1", "A 123", "TK", "2563", "TK ABC", "TK 123456", "TURK 123", "TUR 123456", "12 345", "T K 123", "TK-1 23",
    ];

    [Theory]
    [MemberData(nameof(Valid))]
    public void Application_rule_accepts_a_two_or_three_character_code_and_up_to_five_digits(string number)
    {
        Assert.True(FlightNumberFormat.IsValid(number));
        Assert.Null(FlightNumberFormat.Validate(number));
    }

    [Theory]
    [MemberData(nameof(Invalid))]
    public void Application_rule_rejects_a_one_character_code_and_other_broken_numbers(string number)
    {
        Assert.False(FlightNumberFormat.IsValid(number));
        Assert.NotNull(FlightNumberFormat.Validate(number));
    }

    [Theory]
    [MemberData(nameof(Valid))]
    public void Web_rule_accepts_what_the_application_accepts(string number) => Assert.Null(WebFormat.Validate(number));

    [Theory]
    [MemberData(nameof(Invalid))]
    public void Web_rule_rejects_what_the_application_rejects(string number) => Assert.NotNull(WebFormat.Validate(number));

    [Theory]
    [InlineData("Y 75201", "The code portion must be 2 to 3 characters.")]
    [InlineData("Y75201", "The code portion must be 2 to 3 characters.")]
    [InlineData("TURK 123", "The code portion must be 2 to 3 characters.")]
    [InlineData("TK 12A45", "The number portion must be 1 to 5 digits.")]
    public void Both_rules_give_the_same_field_error(string number, string message)
    {
        Assert.Equal(message, FlightNumberFormat.Validate(number));
        Assert.Equal(message, WebFormat.Validate(number));
    }

    [Theory]
    [InlineData("tk2563", "TK 2563")]
    [InlineData("TK 2563", "TK 2563")]
    [InlineData("u2 1234", "U2 1234")]
    [InlineData("9w123", "9W 123")]
    [InlineData("TUR 12345", "TUR12345")]
    public void Normalize_gives_the_same_result_in_both_copies(string number, string expected)
    {
        Assert.Equal(expected, FlightNumberFormat.Normalize(number));
        Assert.Equal(expected, WebFormat.Normalize(number));
    }

    [Fact]
    public void An_empty_number_is_left_to_the_required_check_in_the_web_field()
    {
        Assert.Null(WebFormat.Validate(""));
        Assert.False(FlightNumberFormat.IsValid(" "));
    }

    [Theory]
    [InlineData("TK 2563", true)]
    [InlineData("U2 1234", true)]
    [InlineData("Y 75201", false)]
    [InlineData("Y75201", false)]
    public void Create_update_code_share_and_seasonal_validators_follow_the_rule(string number, bool valid)
    {
        Assert.Equal(valid, new ArrivalCreateRequestValidator().Validate(new ArrivalCreateRequest("TK", number, _time, "LHR")).IsValid);
        Assert.Equal(valid, new DepartureCreateRequestValidator().Validate(new DepartureCreateRequest("TK", number, _time, "LHR")).IsValid);
        Assert.Equal(valid, new CodeShareRequestValidator().Validate(new CodeShareRequest("LH", number)).IsValid);
        Assert.Equal(valid, new UpdateArrivalFlightRequestValidator().Validate(new UpdateArrivalFlightRequest(_time, "LHR", "J", number, "SKD")).Errors
            .All(e => e.PropertyName != nameof(UpdateArrivalFlightRequest.FlightNumber)));
        Assert.Equal(valid, new UpdateDepartureFlightRequestValidator().Validate(new UpdateDepartureFlightRequest(_time, "LHR", "J", number, "SKD")).Errors
            .All(e => e.PropertyName != nameof(UpdateDepartureFlightRequest.FlightNumber)));
    }

    [Fact]
    public void The_error_text_is_the_code_rule()
    {
        var result = new ArrivalCreateRequestValidator().Validate(new ArrivalCreateRequest("TK", "Y 75201", _time, "LHR"));

        Assert.Contains(result.Errors, e => e.PropertyName == "FlightNumber" && e.ErrorMessage == "The code portion must be 2 to 3 characters.");
    }

    [Theory]
    [InlineData("TK 2563", true)]
    [InlineData("Y 75201", false)]
    public void Seasonal_schedule_validators_follow_the_rule(string number, bool valid)
    {
        var arrival = new SeasonalFlightScheduleArrivalFlightRequest("W26", "TK", number, null, null, null, "1234567", 1, false, null, false, null,
            _time, _time, _time.AddDays(30), "LHR");
        var departure = new SeasonalFlightScheduleDepartureFlightRequest("W26", "TK", number, null, null, null, "1234567", 1, false, null, false, null,
            _time, null, _time, _time.AddDays(30), "LHR");

        Assert.Equal(valid, new SeasonalFlightScheduleArrivalFlightRequestValidator().Validate(arrival).Errors.All(e => e.PropertyName != "FlightNumber"));
        Assert.Equal(valid, new SeasonalFlightScheduleDepartureFlightRequestValidator().Validate(departure).Errors.All(e => e.PropertyName != "FlightNumber"));
    }
}

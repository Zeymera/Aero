using Aero.Flight.Contracts.Requests.Flights;
using FluentValidation;

namespace Aero.Flight.Application.OpsFlights.Validators;

public sealed class ArrivalCreateRequestValidator : AbstractValidator<ArrivalCreateRequest>
{
    public ArrivalCreateRequestValidator()
    {
        RuleFor(x => x.AirlineCode).NotEmpty().MaximumLength(3);
        RuleFor(x => x.FlightNumber).NotEmpty().MaximumLength(FlightNumberFormat.MaxLength)
            .Must(n => FlightNumberFormat.Validate(n) is null)
            .WithMessage((_, n) => FlightNumberFormat.Validate(n));
        RuleFor(x => x.OriginAirportCode).NotEmpty().When(x => string.IsNullOrWhiteSpace(x.PreviousAirportCode))
            .WithMessage("Give the origin or the previous airport.").MaximumLength(4);
        RuleFor(x => x.PreviousAirportCode).MaximumLength(4);
        RuleFor(x => x.FlightTypeCode).MaximumLength(10);
        RuleFor(x => x.CallSign).MaximumLength(20);
        RuleFor(x => x.OperatingAirlineCode).MaximumLength(3);
        RuleFor(x => x.AircraftCode).MaximumLength(20);
        RuleFor(x => x.AircraftTypeCode).MaximumLength(10);
        RuleFor(x => x.TerminalCode).MaximumLength(10);
        RuleFor(x => x.HandlingAgentCode).MaximumLength(10);
        RuleFor(x => x.Comment).MaximumLength(250);
    }
}

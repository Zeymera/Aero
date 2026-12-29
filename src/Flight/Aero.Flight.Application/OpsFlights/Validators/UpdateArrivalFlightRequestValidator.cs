using Aero.Flight.Contracts.Requests.Flights;
using FluentValidation;

namespace Aero.Flight.Application.OpsFlights.Validators;

public sealed class UpdateArrivalFlightRequestValidator : AbstractValidator<UpdateArrivalFlightRequest>
{
    public UpdateArrivalFlightRequestValidator(TimeProvider? clock = null)
    {
        clock ??= TimeProvider.System;
        RuleFor(x => x).Custom((x, context) =>
        {
            foreach (var error in FlightTimeRules.Arrival(x.TouchDown, x.OnBlock, clock.GetUtcNow()))
                context.AddFailure(error.StartsWith("Touchdown", StringComparison.Ordinal) ? nameof(x.TouchDown) : nameof(x.OnBlock), error);
        });
        RuleFor(x => x.OriginAirportCode).NotEmpty().When(x => string.IsNullOrWhiteSpace(x.PreviousAirportCode))
            .WithMessage("Give the origin or the previous airport.").MaximumLength(4);
        RuleFor(x => x.PreviousAirportCode).MaximumLength(4);
        RuleFor(x => x.FlightTypeCode).NotEmpty().MaximumLength(10);
        RuleFor(x => x.FlightNumber).NotEmpty().MaximumLength(FlightNumberFormat.MaxLength)
            .Must(FlightNumberFormat.IsValid)
            .WithMessage("Flight number must be a code (max 3 chars) followed by a number (max 5 digits), e.g. \"TK 2563\" or \"SXS45862\".");
        RuleFor(x => x.StatusCode).NotEmpty().MaximumLength(10);
        RuleFor(x => x.CallSign).MaximumLength(20);
        RuleFor(x => x.OperatingAirlineCode).MaximumLength(3);
        RuleFor(x => x.AirlineCode).NotEmpty().MaximumLength(3).When(x => x.AirlineCode is not null);
        RuleFor(x => x.AircraftCode).MaximumLength(20);
        RuleFor(x => x.AircraftTypeCode).MaximumLength(10);
        RuleFor(x => x.TerminalCode).MaximumLength(10);
        RuleFor(x => x.HandlingAgentCode).MaximumLength(10);
        RuleFor(x => x.Comment).MaximumLength(250);
    }
}

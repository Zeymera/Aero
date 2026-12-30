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
            if (x.ClearTouchDown && x.TouchDown is not null)
                context.AddFailure(nameof(x.TouchDown), "Touchdown cannot be given and cleared in the same request.");
            if (x.ClearOnBlock && x.OnBlock is not null)
                context.AddFailure(nameof(x.OnBlock), "On block cannot be given and cleared in the same request.");
            foreach (var error in FlightTimeRules.Arrival(x.ClearTouchDown ? null : x.TouchDown, x.ClearOnBlock ? null : x.OnBlock, clock.GetUtcNow()))
                context.AddFailure(error.StartsWith("Touchdown", StringComparison.Ordinal) ? nameof(x.TouchDown) : nameof(x.OnBlock), error);
        });
        RuleFor(x => x.OriginAirportCode).NotEmpty().When(x => string.IsNullOrWhiteSpace(x.PreviousAirportCode))
            .WithMessage("Give the origin or the previous airport.").MaximumLength(4);
        RuleFor(x => x.PreviousAirportCode).MaximumLength(4);
        RuleFor(x => x.FlightTypeCode).NotEmpty().MaximumLength(10);
        RuleFor(x => x.FlightNumber).NotEmpty().MaximumLength(FlightNumberFormat.MaxLength)
            .Must(n => FlightNumberFormat.Validate(n) is null)
            .WithMessage((_, n) => FlightNumberFormat.Validate(n));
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

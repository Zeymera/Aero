using Aero.Flight.Contracts.Requests.Flights;
using FluentValidation;

namespace Aero.Flight.Application.OpsFlights.CodeShares;

public sealed class CodeShareRequestValidator : AbstractValidator<CodeShareRequest>
{
    public CodeShareRequestValidator()
    {
        RuleFor(x => x.AirlineCode).NotEmpty().MaximumLength(3);
        RuleFor(x => x.FlightNumber).NotEmpty().MaximumLength(FlightNumberFormat.MaxLength)
            .Must(n => FlightNumberFormat.Validate(n) is null)
            .WithMessage((_, n) => FlightNumberFormat.Validate(n));
    }
}

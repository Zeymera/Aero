using Aero.Flight.Contracts.Requests.Flights;
using Aero.Flight.Contracts.Responses.Flights;
using Aero.Flight.Web.Services.Flights;
using Aero.Shared.Application.Managers;
using Aero.Shared.Contracts.Responses;
using MudBlazor;

namespace Aero.Flight.Web.Pages.Flights;

public partial class FlightEditPanel
{
    private async Task LoadAsync()
    {
        _loading = true;
        try
        {
            await FetchAndPopulateAsync();
        }
        finally
        {
            _loading = false;
        }
    }

    private async Task RefreshAsync()
    {
        _refreshing = true;
        try
        {
            await FetchAndPopulateAsync();
            if (!_notFound)
                Snackbar.Add("Flight refreshed.", Severity.Success);
        }
        finally
        {
            _refreshing = false;
        }
    }

    private async Task FetchAndPopulateAsync()
    {
        _notFound = false;
        try
        {
            if (_isArrival)
            {
                _arrival = await Flights.GetArrivalDetailAsync(Id!.Value);
                _departure = null;
                PopulateFromArrival(_arrival);
            }
            else
            {
                _departure = await Flights.GetDepartureDetailAsync(Id!.Value);
                _arrival = null;
                PopulateFromDeparture(_departure);
            }
        }
        catch (ApiException ex) when (ex.StatusCode == 404)
        {
            _notFound = true;
        }
        catch (ApiException ex)
        {
            Snackbar.Add($"Failed to load flight: {ex.Message}", Severity.Error);
            _notFound = true;
        }
        catch (Exception)
        {
            Snackbar.Add("Could not reach the API while loading the flight.", Severity.Error);
            _notFound = true;
        }
    }

    private void PopulateFromArrival(ArrivalFlightDetail d)
    {
        _title = $"{d.AirlineCode}/{d.FlightNumber}";
        _model.AirlineCode = d.AirlineCode;
        _flightDate = d.FlightDate;
        _linkedFlightId = d.DepartureFlightId;

        _model.FlightNumber = d.FlightNumber;
        _model.StatusCode = d.Status;
        _storedStatus = d.Status;

        var local = TimeZoneManager.ToLocal(d.Sta, _timeZoneManager);
        _model.ScheduledDate = local.Date;
        _model.ScheduledTime = local.TimeOfDay;
        _model.AirportCode = d.OriginAirportCode;
        _model.StopAirportCode = d.PreviousAirportCode;
        _model.CallSign = d.CallSign ?? "";
        _model.OperatingAirlineCode = d.OperatingAirlineCode ?? "";
        _model.FlightTypeCode = d.FlightTypeCode ?? "";
        _model.AircraftCode = d.AircraftCode ?? "";
        _model.AircraftTypeCode = d.AircraftTypeCode ?? "";
        _model.TerminalCode = d.TerminalCode ?? "";
        _model.HandlingAgentCode = d.HandlingAgentCode ?? "";
        _model.Comment = d.Comment ?? "";
        _model.PaxTotal = d.PaxTotal;
        _model.CodeshareNumber = d.CodeshareNumber;
        _model.CountryType = d.CountryType ?? "";
        _model.ParkPositionCode = d.ParkPositionCode ?? "";

        _model.DivertAirportCode = d.DivertAirportCode ?? "";

        (_model.EtaDate, _model.EtaTime) = ToLocalPair(d.Eta);
        var (actualDate, actualTime) = ToLocalPair(d.ActualArrival);
        _actualArrival = actualDate is { } day ? $"{day.ToString(_dateFormat)} {actualTime:hh\\:mm}" : "";
        (_model.TouchDownDate, _model.TouchDownTime) = ToLocalPair(d.TouchDown);
        (_model.OnBlockDate, _model.OnBlockTime) = ToLocalPair(d.OnBlock);
        _clearTouchDown = _clearOnBlock = false;

        _model.PaxTransit = d.LoadInfo.PaxTransit;
        _model.PaxAssistanceRequired = d.LoadInfo.PaxAssistanceRequired;
        _model.Pax1 = d.LoadInfo.Pax1;
        _model.Pax2 = d.LoadInfo.Pax2;
        _model.Pax3 = d.LoadInfo.Pax3;
        _model.CrewNumber = d.LoadInfo.CrewNumber;
        _model.CrewCockpit = d.LoadInfo.CrewCockpit;
        _model.BaggageWeight = d.LoadInfo.BaggageWeight;
        _model.BaggageTotal = d.LoadInfo.BaggageTotal;
        _model.CargoWeight = d.LoadInfo.CargoWeight;
        _model.MailWeight = d.LoadInfo.MailWeight;
        _model.TotalWeight = d.LoadInfo.TotalWeight;
        _model.EquipmentWeight = d.LoadInfo.EquipmentWeight;
        _model.CabinLuggage = d.LoadInfo.CabinLuggage;
    }

    private void PopulateFromDeparture(DepartureFlightDetail d)
    {
        _title = $"{d.AirlineCode}/{d.FlightNumber}";
        _model.AirlineCode = d.AirlineCode;
        _flightDate = d.FlightDate;
        _linkedFlightId = d.ArrivalFlightId;

        _model.FlightNumber = d.FlightNumber;
        _model.StatusCode = d.Status;
        _storedStatus = d.Status;

        var local = TimeZoneManager.ToLocal(d.Std, _timeZoneManager);
        _model.ScheduledDate = local.Date;
        _model.ScheduledTime = local.TimeOfDay;
        _model.AirportCode = d.DestinationAirportCode;
        _model.StopAirportCode = d.NextAirportCode;
        _model.CallSign = d.CallSign ?? "";
        _model.OperatingAirlineCode = d.OperatingAirlineCode ?? "";
        _model.FlightTypeCode = d.FlightTypeCode ?? "";
        _model.AircraftCode = d.AircraftCode ?? "";
        _model.AircraftTypeCode = d.AircraftTypeCode ?? "";
        _model.TerminalCode = d.TerminalCode ?? "";
        _model.HandlingAgentCode = d.HandlingAgentCode ?? "";
        _model.Comment = d.Comment ?? "";
        _model.PaxTotal = d.PaxTotal;
        _model.CodeshareNumber = d.CodeshareNumber;
        _model.CountryType = d.CountryType ?? "";
        _model.ParkPositionCode = d.ParkPositionCode ?? "";

        (_model.EtdDate, _model.EtdTime) = ToLocalPair(d.Etd);
        (_model.OffBlockDate, _model.OffBlockTime) = ToLocalPair(d.OffBlock);
        (_model.TakeOffDate, _model.TakeOffTime) = ToLocalPair(d.TakeOff);
        var (actualDate, actualTime) = ToLocalPair(d.ActualDeparture);
        _actualDeparture = actualDate is { } day ? $"{day.ToString(_dateFormat)} {actualTime:hh\\:mm}" : "";

        _model.PaxTransit = d.LoadInfo.PaxTransit;
        _model.PaxAssistanceRequired = d.LoadInfo.PaxAssistanceRequired;
        _model.Pax1 = d.LoadInfo.Pax1;
        _model.Pax2 = d.LoadInfo.Pax2;
        _model.Pax3 = d.LoadInfo.Pax3;
        _model.CrewNumber = d.LoadInfo.CrewNumber;
        _model.CrewCockpit = d.LoadInfo.CrewCockpit;
        _model.BaggageWeight = d.LoadInfo.BaggageWeight;
        _model.BaggageTotal = d.LoadInfo.BaggageTotal;
        _model.CargoWeight = d.LoadInfo.CargoWeight;
        _model.MailWeight = d.LoadInfo.MailWeight;
        _model.TotalWeight = d.LoadInfo.TotalWeight;
        _model.EquipmentWeight = d.LoadInfo.EquipmentWeight;
        _model.CabinLuggage = d.LoadInfo.CabinLuggage;
    }

    private async Task SaveAsync()
    {
        await _form.ValidateAsync();
        if (Id is null)
            return;
        if (!_form.IsValid)
        {
            Snackbar.Add("Fix the highlighted fields before saving.", Severity.Warning);
            return;
        }

        if (!await BilledFlight.MaySetStatusAsync(_storedStatus, _model.StatusCode, _title, AskAsync))
        {
            _model.StatusCode = _storedStatus;
            return;
        }

        var localDate = _model.ScheduledDate ?? DateTime.Today;
        var localTime = _model.ScheduledTime ?? TimeSpan.Zero;
        var scheduled = TimeZoneManager.ToUtcOffset(localDate.Date + localTime, _timeZoneManager);

        var missingTime = new List<string>();
        var eta = ResolvePair("ETA", _model.EtaDate, _model.EtaTime, d => _model.EtaDate = d, missingTime);
        var touchDown = ResolvePair("Touchdown", _model.TouchDownDate, _model.TouchDownTime, d => _model.TouchDownDate = d, missingTime, actual: true);
        var onBlock = ResolvePair("On block", _model.OnBlockDate, _model.OnBlockTime, d => _model.OnBlockDate = d, missingTime, actual: true);
        var etd = ResolvePair("ETD", _model.EtdDate, _model.EtdTime, d => _model.EtdDate = d, missingTime);
        var offBlock = ResolvePair("Off block", _model.OffBlockDate, _model.OffBlockTime, d => _model.OffBlockDate = d, missingTime, actual: true);
        var takeOff = ResolvePair("Take-off", _model.TakeOffDate, _model.TakeOffTime, d => _model.TakeOffDate = d, missingTime, actual: true);
        if (missingTime.Count > 0)
        {
            Snackbar.Add($"Not saved: enter a time for {string.Join(", ", missingTime)} or clear the date.", Severity.Error);
            return;
        }

        _saving = true;
        _touchDownError = null;
        _takeOffError = null;
        try
        {
            FlightResponse response;
            if (_isArrival)
            {
                var request = new UpdateArrivalFlightRequest(
                    scheduled,
                    _model.AirportCode,
                    _model.FlightTypeCode,
                    _model.FlightNumber,
                    _model.StatusCode,
                    Blank(_model.CallSign),
                    Blank(_model.OperatingAirlineCode),
                    Blank(_model.AircraftCode),
                    Blank(_model.AircraftTypeCode),
                    Blank(_model.TerminalCode),
                    Blank(_model.HandlingAgentCode),
                    Blank(_model.Comment),
                    _model.PaxTotal,
                    _model.CodeshareNumber,
                    Blank(_model.DivertAirportCode),
                    eta,
                    touchDown,
                    onBlock,
                    _model.PaxTransit,
                    _model.PaxAssistanceRequired,
                    _model.Pax1,
                    _model.Pax2,
                    _model.Pax3,
                    _model.CrewNumber,
                    _model.CrewCockpit,
                    _model.BaggageWeight,
                    _model.BaggageTotal,
                    _model.CargoWeight,
                    _model.MailWeight,
                    _model.TotalWeight,
                    _model.EquipmentWeight,
                    _model.CabinLuggage,
                    Blank(_model.ParkPositionCode),
                    Blank(_model.StopAirportCode) ?? _model.AirportCode,
                    Blank(_model.AirlineCode),
                    _clearTouchDown && _model.TouchDownDate is null && _model.TouchDownTime is null,
                    _clearOnBlock && _model.OnBlockDate is null && _model.OnBlockTime is null);
                response = await Flights.UpdateArrivalAsync(Id.Value, request);
            }
            else
            {
                var request = new UpdateDepartureFlightRequest(
                    scheduled,
                    _model.AirportCode,
                    _model.FlightTypeCode,
                    _model.FlightNumber,
                    _model.StatusCode,
                    Blank(_model.CallSign),
                    Blank(_model.OperatingAirlineCode),
                    Blank(_model.AircraftCode),
                    Blank(_model.AircraftTypeCode),
                    Blank(_model.TerminalCode),
                    Blank(_model.HandlingAgentCode),
                    Blank(_model.Comment),
                    _model.PaxTotal,
                    _model.CodeshareNumber,
                    etd,
                    offBlock,
                    takeOff,
                    _model.PaxTransit,
                    _model.PaxAssistanceRequired,
                    _model.Pax1,
                    _model.Pax2,
                    _model.Pax3,
                    _model.CrewNumber,
                    _model.CrewCockpit,
                    _model.BaggageWeight,
                    _model.BaggageTotal,
                    _model.CargoWeight,
                    _model.MailWeight,
                    _model.TotalWeight,
                    _model.EquipmentWeight,
                    _model.CabinLuggage,
                    Blank(_model.ParkPositionCode),
                    Blank(_model.StopAirportCode) ?? _model.AirportCode,
                    Blank(_model.AirlineCode));
                response = await Flights.UpdateDepartureAsync(Id.Value, request);
            }

            Snackbar.Add($"Flight {response.AirlineCode}{response.FlightNumber} saved.", Severity.Success);
            await LoadAsync();
        }
        catch (ApiException ex)
        {
            _touchDownError = ex.Errors.FirstOrDefault(e => e.StartsWith("Touchdown", StringComparison.Ordinal));
            _takeOffError = ex.Errors.FirstOrDefault(e => e.StartsWith("Take-off", StringComparison.Ordinal));
            Snackbar.Add($"Failed to save flight: {ex.Message}", Severity.Error);
        }
        catch (Exception)
        {
            Snackbar.Add("Could not reach the API while saving the flight.", Severity.Error);
        }
        finally
        {
            _saving = false;
        }
    }

    private Task<bool?> AskAsync(string title, string message) =>
        DialogService.ShowMessageBoxAsync(title, message, yesText: BilledFlight.ConfirmYes, cancelText: "Cancel");

    private async Task DeleteAsync()
    {
        if (Id is null)
            return;

        var deleteLinkedFlight = false;

        if (_linkedFlightId is { } linkedId)
        {
            var linkedKind = _isArrival ? "Departure" : "Arrival";
            var choice = await DialogService.ShowMessageBoxAsync(
                "Delete Flight",
                $"{_title ?? "This flight"} is linked to {linkedKind} flight #{linkedId}. " +
                "Delete only this flight, or both linked flights? This cannot be undone.",
                yesText: "Delete Both", noText: "Delete This Only", cancelText: "Cancel");
            if (choice is null)
                return;

            deleteLinkedFlight = choice == true;
        }
        else
        {
            var confirmed = await DialogService.ShowMessageBoxAsync(
                "Delete Flight", $"Permanently delete {_title ?? "this flight"}? This cannot be undone.",
                yesText: "Delete", cancelText: "Cancel");
            if (confirmed != true)
                return;
        }

        _deleting = true;
        try
        {
            if (_isArrival)
                await Flights.DeleteArrivalAsync(Id.Value, deleteLinkedFlight);
            else
                await Flights.DeleteDepartureAsync(Id.Value, deleteLinkedFlight);

            Snackbar.Add("Flight deleted.", Severity.Success);
            if (OnDeleted.HasDelegate)
                await OnDeleted.InvokeAsync();

            if (OnClose.HasDelegate)
                await OnClose.InvokeAsync();
            else
                Navigation.NavigateTo("/flights");
        }
        catch (ApiException ex)
        {
            Snackbar.Add($"Failed to delete flight: {ex.Message}", Severity.Error);
        }
        catch (Exception)
        {
            Snackbar.Add("Could not reach the API while deleting the flight.", Severity.Error);
        }
        finally
        {
            _deleting = false;
        }
    }

    private async Task UnlinkAsync()
    {
        if (Id is null || _linkedFlightId is not { } linkedId)
            return;

        var linkedKind = _isArrival ? "Departure" : "Arrival";
        var confirmed = await DialogService.ShowMessageBoxAsync(
            "Unlink Flight", $"Unlink {_title ?? "this flight"} from {linkedKind} flight #{linkedId}? Neither flight is deleted.",
            yesText: "Unlink", cancelText: "Cancel");
        if (confirmed != true)
            return;

        try
        {
            if (_isArrival)
                await Flights.UnlinkArrivalAsync(Id.Value);
            else
                await Flights.UnlinkDepartureAsync(Id.Value);

            _linkedFlightId = null;
            Snackbar.Add("Flights unlinked.", Severity.Success);

            if (OnLinkChanged.HasDelegate)
                await OnLinkChanged.InvokeAsync();
        }
        catch (ApiException ex)
        {
            Snackbar.Add($"Failed to unlink flight: {ex.Message}", Severity.Error);
        }
        catch (Exception)
        {
            Snackbar.Add("Could not reach the API while unlinking the flight.", Severity.Error);
        }
    }

    private async Task LinkAsync()
    {
        if (Id is null)
            return;

        var localDate = _model.ScheduledDate ?? DateTime.Today;
        var localTime = _model.ScheduledTime ?? TimeSpan.Zero;
        var scheduled = TimeZoneManager.ToUtcOffset(localDate.Date + localTime, _timeZoneManager);

        var parameters = new DialogParameters<LinkFlightDialog>
        {
            { x => x.IsArrival, _isArrival },
            { x => x.MetadataTime, scheduled },
        };
        var options = new DialogOptions { MaxWidth = MaxWidth.Small, FullWidth = true, CloseButton = true };
        var dialog = await DialogService.ShowAsync<LinkFlightDialog>(
            $"Link to {(_isArrival ? "Departure" : "Arrival")}", parameters, options);
        var result = await dialog.Result;
        if (result is null || result.Canceled || result.Data is not long otherId)
            return;

        try
        {
            if (_isArrival)
                await Flights.LinkArrivalAsync(Id.Value, otherId);
            else
                await Flights.LinkDepartureAsync(Id.Value, otherId);

            _linkedFlightId = otherId;
            Snackbar.Add("Flights linked.", Severity.Success);

            if (OnLinkChanged.HasDelegate)
                await OnLinkChanged.InvokeAsync();
        }
        catch (ApiException ex)
        {
            Snackbar.Add($"Failed to link flight: {ex.Message}", Severity.Error);
        }
        catch (Exception)
        {
            Snackbar.Add("Could not reach the API while linking the flight.", Severity.Error);
        }
    }

    private async Task NavigateToLinkedAsync()
    {
        if (_linkedFlightId is not { } linkedId || !OnNavigateToLinked.HasDelegate)
            return;

        var linkedDirection = _isArrival ? "departure" : "arrival";
        await OnNavigateToLinked.InvokeAsync((linkedDirection, linkedId));
    }

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    private DateTime FlightDay => _flightDate.ToDateTime(TimeOnly.MinValue);

    private DateTime ActualDay(TimeSpan time) => LocalDateTimePair.DefaultDay(time, FlightDay, _timeZoneManager, TimeProvider.System.GetUtcNow());

    private void ClearTouchDown()
    {
        (_model.TouchDownDate, _model.TouchDownTime) = (null, null);
        _clearTouchDown = true;
        _touchDownError = null;
    }

    private void ClearOnBlock()
    {
        (_model.OnBlockDate, _model.OnBlockTime) = (null, null);
        _clearOnBlock = true;
    }

    private void OnOnBlockDateChanged(DateTime? value)
    {
        _model.OnBlockDate = value;
        _clearOnBlock = false;
    }

    private void OnOnBlockTimeChanged(TimeSpan? value)
    {
        _model.OnBlockTime = value;
        if (value is not null)
            _model.OnBlockDate ??= ActualDay(value.Value);
        _clearOnBlock = false;
    }

    private void OnTouchDownDateChanged(DateTime? value)
    {
        _model.TouchDownDate = value;
        _clearTouchDown = false;
        _touchDownError = null;
    }

    private void OnTouchDownTimeChanged(TimeSpan? value)
    {
        _model.TouchDownTime = value;
        if (value is not null)
            _model.TouchDownDate ??= ActualDay(value.Value);
        _clearTouchDown = false;
        _touchDownError = null;
    }

    private void OnTakeOffDateChanged(DateTime? value)
    {
        _model.TakeOffDate = value;
        _takeOffError = null;
    }

    private void OnTakeOffTimeChanged(TimeSpan? value)
    {
        _model.TakeOffTime = value;
        if (value is not null)
            _model.TakeOffDate ??= ActualDay(value.Value);
        _takeOffError = null;
    }

    private void OnEtaTimeChanged(TimeSpan? value)
    {
        _model.EtaTime = value;
        if (value is not null)
            _model.EtaDate ??= FlightDay;
    }

    private void OnEtdTimeChanged(TimeSpan? value)
    {
        _model.EtdTime = value;
        if (value is not null)
            _model.EtdDate ??= FlightDay;
    }

    private void OnOffBlockTimeChanged(TimeSpan? value)
    {
        _model.OffBlockTime = value;
        if (value is not null)
            _model.OffBlockDate ??= ActualDay(value.Value);
    }

    private (DateTime? Date, TimeSpan? Time) ToLocalPair(DateTimeOffset? utc)
    {
        if (utc is not { } value)
            return (null, null);

        var local = TimeZoneManager.ToLocal(value, _timeZoneManager);
        return (local.Date, local.TimeOfDay);
    }

    private DateTimeOffset? ResolvePair(string label, DateTime? date, TimeSpan? time, Action<DateTime?> setDate, List<string> missingTime, bool actual = false)
    {
        var result = LocalDateTimePair.Resolve(date, time, FlightDay, _timeZoneManager, actual ? TimeProvider.System.GetUtcNow() : null);
        if (result.Outcome == LocalDateTimePair.Outcome.TimeMissing)
            missingTime.Add(label);
        else if (result.Outcome == LocalDateTimePair.Outcome.DateDefaulted)
            setDate(result.Date);
        return result.Value;
    }

    private string CountryTypeLabel(string code)
    {
        if (string.IsNullOrWhiteSpace(code))
            return "—";

        var match = _countryTypes.FirstOrDefault(c => string.Equals(c.Code, code, StringComparison.OrdinalIgnoreCase));
        return match?.Label ?? code;
    }

    private Color StatusColor(string status) => FlightStatusColors.Resolve(_statusColors, status.ToUpperInvariant());
}

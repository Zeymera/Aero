# Small airport mode

For an airport with a few flights a day where nobody types every actual time. It is a setting of one airport (tenant), not of the system. It has two independent switches, both off by default: auto touchdown (the arrival half) and auto take-off (the departure half). A half that is off does none of its work below; the job runs when either is on, and each half only does its own work.

## Settings

Edit them on the Flight Settings page (`/admin/settings`, group `SmallAirport`). A user with only the view permission sees no edit controls. The seeder creates them for every tenant, with these defaults; an existing value is never changed. The seeder carries an existing tenant over: when the old single switch `SmallAirport.Enabled` is true, both new switches are created true (a new key that already exists is never changed), then `SmallAirport.Enabled` and the old ATD rows (`DepartureAtdAfterOffBlockMinutes`, `CompleteDepartureAfterAtdMinutes`) are deleted.

| Setting | Default | Meaning |
|---------|---------|---------|
| `SmallAirport.AutoTouchdown.Enabled` | `false` | Arrival half: touchdown from on block, and the arrival statuses from the times. |
| `SmallAirport.AutoTakeOff.Enabled` | `false` | Departure half: take-off from off block, and the departure statuses from the times. |
| `SmallAirport.ArrivalTouchdownBeforeOnBlockMinutes` | 10 | Touchdown = on block minus this. |
| `SmallAirport.DepartureTakeOffAfterOffBlockMinutes` | 10 | Take-off = off block plus this. |
| `SmallAirport.CompleteArrivalAfterOnBlockMinutes` | 10 | An arrival is COM this long after on block. |
| `SmallAirport.CompleteDepartureAfterTakeOffMinutes` | 10 | A departure is COM this long after take-off. |

A missing or negative minutes value counts as 10. Values are read through `IAeroConfigManager`, so a change can take up to 30 seconds to show.

## Arrival: touchdown from on block

With `SmallAirport.AutoTouchdown.Enabled` on, when an arrival is saved with an on block time and no touchdown, touchdown is set to on block minus N. This holds for the API and screens (`FlightUpdateService.ReplaceArrivalAsync`) and for inbound messages (`PatchArrivalAsync`). A touchdown that is already set is never changed. There is no ATA; the arrival actual time is calculated (see `docs/flight-status-rules.md`).

## Departure and status: the job

`SmallAirportFlightJob` runs every 60 seconds for each tenant (`JobSchedule`, seeded for every tenant, a no-op while both switches are off). `SmallAirportFlightProcessor` does the work; the arrival lines need auto touchdown on, the departure lines need auto take-off on:

- Departure with off block and no take-off: once now is at or after off block plus N, take-off is set to off block plus N. Entering off block does not set take-off at once. A take-off that is set is never changed. There is no ATD; the departure actual time is calculated (see `docs/flight-status-rules.md`).
- Arrival: a missing touchdown is filled from on block minus N (as when saved), touchdown set gives LND, on block set gives ONB, and COM once now is at or after on block plus N.
- Departure: take-off set gives AIR, and COM once now is at or after take-off plus N.

Every status change is checked by `FlightStatusPolicy` with no billing rights. A refused change is skipped and a warning is logged (flight, from, to, reason). Only forward moves are made. CNL, DIV, INV and COM flights are never touched, and a flight whose status is not updatable (billed) is skipped. A save refused by `BilledFlightGuard` is logged and skipped. When a flight reaches COM its open gate, belt and counter allocations are closed, as on any other status change.

## Audit

The job has no user. Its saves are written to the flight audit by the normal audit interceptor with the user `system`, and each time or status it sets is also logged (`Small airport mode: ...`). The flight change event goes out through the outbox like any other change.

## Not covered

Rules of the rule engine are not evaluated for the job's changes. Off block alone does not set status OFB. Existing flights are not back-filled when the mode is switched on; only flights saved or reaching their time afterwards change.

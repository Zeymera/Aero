# Auto set

For an airport where nobody types every actual time, the system can set touchdown and take-off itself and move the statuses from the times. It is a setting of one airport (tenant), not of the system. It has two independent switches, both off by default: auto touchdown (the arrival half) and auto take-off (the departure half). A half that is off does none of its work below; the job runs when either is on, and each half only does its own work.

## Settings

Edit them on the Flight Settings page (`/admin/settings`, group `AutoSet`). A user with only the view permission sees no edit controls. The seeder creates them for every tenant, with these defaults; an existing value is never changed. They replace the earlier `SmallAirport.*` settings, which the seeder carries over and then deletes: when `SmallAirport.Enabled` was true both `.Enabled` switches are created true, a minute value the tenant had changed moves to its new key (`SmallAirport.ArrivalTouchdownBeforeOnBlockMinutes` to `AutoSet.TouchdownBeforeOnBlockMinutes`, `SmallAirport.DepartureTakeOffAfterOffBlockMinutes` or the older `DepartureAtdAfterOffBlockMinutes` to `AutoSet.TakeOffAfterOffBlockMinutes`, the two Complete settings under the same name), and then every `SmallAirport.*` row is removed. The job schedule row `SmallAirportFlightJob` is renamed to `AutoSetFlightJob` the same way.

| Setting | Default | Meaning |
|---------|---------|---------|
| `AutoSet.Touchdown.Enabled` | `false` | Arrival half: touchdown from on block, and the arrival statuses from the times. |
| `AutoSet.TakeOff.Enabled` | `false` | Departure half: take-off from off block, and the departure statuses from the times. |
| `AutoSet.TouchdownBeforeOnBlockMinutes` | 10 | Touchdown = on block minus this. |
| `AutoSet.TakeOffAfterOffBlockMinutes` | 10 | Take-off = off block plus this. |
| `AutoSet.CompleteArrivalAfterOnBlockMinutes` | 10 | An arrival is COM this long after on block. |
| `AutoSet.CompleteDepartureAfterTakeOffMinutes` | 10 | A departure is COM this long after take-off. |

A missing or negative minutes value counts as 10. Values are read through `IAeroConfigManager`, so a change can take up to 30 seconds to show.

## Arrival: touchdown from on block

With `AutoSet.Touchdown.Enabled` on, when an arrival is saved with an on block time and no touchdown, touchdown is set to on block minus N. This holds for the API and screens (`FlightUpdateService.ReplaceArrivalAsync`) and for inbound messages (`PatchArrivalAsync`). A touchdown that is already set is never changed. There is no ATA; the arrival actual time is calculated (see `docs/flight-status-rules.md`).

The arrival edit panel can clear a saved touchdown or on block with the X in its time field (the request carries `ClearTouchDown` / `ClearOnBlock`; a missing time alone still means no change). The save that clears touchdown does not fill it again, but while on block is set and auto touchdown is on, the next job run fills it again (on block minus N). Clear on block too to remove both. Clearing does not change the status: an arrival in ONB with its on block cleared stays ONB.

## Departure and status: the job

`AutoSetFlightJob` runs every 60 seconds for each tenant (`JobSchedule`, seeded for every tenant, a no-op while both switches are off). `AutoSetFlightProcessor` does the work; the arrival lines need auto touchdown on, the departure lines need auto take-off on:

- Departure with off block and no take-off: once now is at or after off block plus N, take-off is set to off block plus N. Entering off block does not set take-off at once. A take-off that is set is never changed. There is no ATD; the departure actual time is calculated (see `docs/flight-status-rules.md`).
- Arrival: a missing touchdown is filled from on block minus N (as when saved), touchdown set gives LND, on block set gives ONB, and COM once now is at or after on block plus N.
- Departure: take-off set gives AIR, and COM once now is at or after take-off plus N.

Every status change is checked by `FlightStatusPolicy` with no billing rights. A refused change is skipped and a warning is logged (flight, from, to, reason). Only forward moves are made. CNL, DIV, INV and COM flights are never touched, and a flight whose status is not updatable (billed) is skipped. A save refused by `BilledFlightGuard` is logged and skipped. When a flight reaches COM its open gate, belt and counter allocations are closed, as on any other status change.

## Audit

The job has no user. Its saves are written to the flight audit by the normal audit interceptor with the user `system`, and each time or status it sets is also logged (`Auto set: ...`). The flight change event goes out through the outbox like any other change.

## Not covered

Rules of the rule engine are not evaluated for the job's changes. Off block alone does not set status OFB. Existing flights are not back-filled when a switch is turned on; only flights saved or reaching their time afterwards change.

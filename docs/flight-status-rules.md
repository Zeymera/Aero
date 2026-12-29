# Flight status rules

One policy, `FlightStatusPolicy` (`src/Flight/Aero.Flight.Domain/Metadatas/FlightStatusPolicy.cs`), decides which status change is allowed. The Flight API, the Flight Web pickers and the inbound message processors all ask it. It judges a change only: a flight that already sits in a status that breaks the table is left alone until someone changes it. Seeders set statuses directly and do not use the policy.

Statuses are in `flight_status.csv`: SKD scheduled, EST estimated, AIR airborne, LND landed, ONB on block, OFB off block, COM completed, CNL cancelled, DIV diverted, INV invoiced.

## Paths

- Arrival: SKD > EST > AIR > LND > ONB > COM
- Departure: SKD > EST > OFB > AIR > COM

## Rules

| # | Rule |
|---|------|
| 1 | Forward along the path may skip steps (SKD to LND is fine). |
| 2 | One step back is allowed as a typo correction. Not out of COM, CNL, DIV or INV. |
| 3 | CNL only from SKD or EST, arrival and departure. Never once the flight has started. |
| 4 | Out of CNL only back to SKD. |
| 5 | DIV is for arrivals, from SKD, EST or AIR. From DIV: AIR (correction), COM or INV. |
| 6 | COM: arrival from LND or ONB (or DIV); departure from AIR. |
| 7 | INV only from COM, CNL or DIV, and only with the `flight.invoice` permission. Nobody leaves INV, except the billing system (below). |
| 8 | Inbound messages follow the same table. A forbidden change is not applied and a warning is logged (flight id, from, to). The rest of the message is still applied. A message never sets INV and never reverses it. |
| 9 | A status whose `is_updatable` is false (INV) locks its flight on the server, whatever the writer. |
| 10 | Rule engine actions that set the Flight Status field follow the same table. A forbidden change is skipped and a warning is logged (rule id, flight id, from, to, reason); the other actions of the rule still run and the save is not failed. Rules hold no billing rights, so a rule never sets INV. |

## Next statuses

A normal user (no billing permission). A status not listed is refused. The current status is always allowed as a no-op.

| From | Arrival may go to | Departure may go to |
|------|-------------------|---------------------|
| SKD | EST, AIR, LND, ONB, CNL, DIV | EST, OFB, AIR, CNL |
| EST | SKD, AIR, LND, ONB, CNL, DIV | SKD, OFB, AIR, CNL |
| OFB | n/a | EST, AIR |
| AIR | EST, LND, ONB, DIV | OFB, COM |
| LND | AIR, ONB, COM | n/a |
| ONB | LND, COM | n/a |
| COM | none | none |
| CNL | SKD | SKD |
| DIV | AIR, COM | n/a |
| INV | none | none |

With `flight.invoice`, COM, CNL and DIV also offer INV.

Examples:

- Arrival AIR to CNL: refused, the flight has started. The message lists "Allowed next statuses: EST, LND, ONB, DIV."
- Arrival ONB to AIR: refused, two steps back. ONB to LND is allowed.
- Departure SKD to COM: refused, a departure completes from AIR only.
- Departure SKD to DIV: refused, only arrivals divert.
- Arrival COM to INV: refused for a normal user, allowed with `flight.invoice`.

## Billing

- `flight.invoice` sets a flight to INV. Seeded to the Admin role and the BillingSystem role.
- `flight.invoice-reverse` sets INV back to COM, nothing else. Seeded only to the BillingSystem role, so no human role has it by default. It can still be given to a role in the role editor.
- The reverse changes only the status. Every other field stays locked by `BilledFlightGuard` (an extra change in the same save is refused). After the reverse the flight can be edited again until INV is set once more.
- The audit log of the flight shows the user and the old and new status, as for any status change.
- Authentication: there is no client-token endpoint. The billing system logs in as a normal user that has the BillingSystem role and calls `PUT /api/flights/{arrivals|departures}/{id}/status` with `{"statusCode":"COM"}`. That role holds `flight.view` and `flight.update` too, which that endpoint needs.

## API

A forbidden change answers `409 FLIGHT_STATUS_NOT_ALLOWED` with the allowed next statuses in the message. A change to an invoiced flight that is not the reverse answers `409 FLIGHT_BILLED`.

## Flight Web

The status picker (flight detail panel) and the status cell of the movements grid list only the statuses the user may pick for that flight and direction, plus the current one. INV is listed only with `flight.invoice`. A user without `flight.update` sees the status as a label, not a picker.

## Time rules

`FlightTimeRules` checks the actual times of a flight when it is saved: on block is not before touchdown, nothing is more than 5 minutes in the future, take-off is not before off block. Touchdown is typed on the flight edit panel (arrival) next to on block; errors about it show on the Touchdown fields, and a touchdown typed there is never overwritten by small airport mode. There is no ATA: the arrival actual time is calculated, never stored or typed (`FlightTimeRules.ArrivalActual`): on block, else touchdown, else ETA, else STA. The arrival detail shows it as `ActualArrival`, and the CSV export and the day sheet use it as the arrival Actual. There is no ATD either: the departure actual time is calculated the same way (`FlightTimeRules.DepartureActual`): take-off, else off block, else ETD, else STD. The departure detail shows it as `ActualDeparture` (read-only on the edit panel), and the CSV export and the day sheet use it as the departure Actual. An inbound departure message sets take-off with `takeOff`; an `atd` field in the JSON is ignored. A linked departure may not have a take-off or off block before the arrival actual time when the arrival has a touchdown or on block; an arrival with only ETA or STA never blocks it, and neither does a departure with only ETD or STD. The rules are the same whether or not small airport mode is on. In that mode touchdown, take-off and the statuses can also be set by the system; see `docs/small-airport-mode.md`.

# Flight CSV export, day sheet and import

Small-airport tools on the Flights page (Flight Web) and the Flight API.

## Export

`GET /api/flights/export` (permission `flight.view`) returns a CSV of flights. Query: `fromDate`, `toDate` (tenant local day;
same window rules as the flight list, at most `Flights.MaxRangeDays`), `direction` (A, D, Arrival, Departure; repeatable),
`airlineCode`, `search`, `terminalCode`, `countryType`, `statuses`, `flightType`, and `delimiter` (`,` by default, `;` for Excel in Turkey).
The Flights page has an Export CSV button that sends the current filter and dates. It keeps all statuses, cancelled (CNL) included. The API names the file `flights_<from>_<to>.csv`; the page download does the same (`flights_2026-12-28_2026-12-30.csv`). With only one date set it is `flights_from_<date>.csv` or `flights_until_<date>.csv`, with none `flights.csv` (the page cannot know the API default window). Optional `excludeCancelled=true` drops CNL flights (the day sheet uses it).

UTF-8 with BOM, CRLF, ISO dates (`yyyy-MM-dd`), 24 hour local times (`yyyy-MM-dd HH:mm`). A text cell that starts with `=`, `+`, `-` or `@`
gets a leading apostrophe so a spreadsheet does not run it as a formula. One row per flight, in time order.

Columns: direction (A/D), airline (IATA), flight_number, flight_date, scheduled, estimated, actual, other_airport (origin or
destination), via_airport (previous or next airport, empty for a direct flight), registration, aircraft_type, flight_type, status,
terminal, gate, belt, counter, stand, delay_minutes (sum), delay_code, pax_total.

## Day sheet

Page `/flights/day-sheet`: pick a date, see the arrivals and departures of that tenant-local day in one table in time order, with a Print
button (the menu and toolbar are hidden when printing) and an Export CSV button for the same day (file `day-sheet_yyyy-MM-dd.csv`, page route `/flights/day-sheet.csv?date=`). Cancelled flights (status CNL) are not listed, in the table or in the CSV; the page says so in a small note. API: `GET /api/flights/day-sheet?date=yyyy-MM-dd`.

## Import

`POST /api/flights/import?dryRun=true|false&allowErrors=true|false` (multipart, field `file`, permission `flight.create`).
`dryRun` defaults to true (nothing is saved), `allowErrors` to false. The template is `GET /api/flights/import-template`
(linked from the dialog):

```
direction,airline,flight_number,scheduled,other_airport
A,TK,TK 1234,2026-12-31 14:35,IST
```

| Column | Required | Notes |
|---|---|---|
| direction | yes | A, D, ARR, DEP (also Arrival, Departure) |
| airline | yes | IATA or ICAO code (or the airline key); must exist |
| flight_number | yes | `TK 1234` (a 2 to 3 character airline code, then 1 to 5 digits, at most 8 characters; a one-character code such as `Y 75201` is an error); digits only (`1234`) are completed with the airline's IATA code and reported as a warning |
| scheduled | yes | STA for an arrival, STD for a departure, in the airport's local time: `yyyy-MM-dd HH:mm`, `dd.MM.yyyy HH:mm`. A `date` column (`yyyy-MM-dd` or `dd.MM.yyyy`) plus a `time` column (`HH:mm`) works too |
| other_airport | yes | origin for an arrival, destination for a departure; IATA or ICAO code, must exist |
| registration | no | must be in the aircraft registry, otherwise the row is an error |
| aircraft_type | no | must exist |
| flight_type | no | must exist; empty means the default type (J) |
| estimated | no | ETA or ETD, full date and time or a time on the scheduled day |
| via_airport | no | previous airport (arrival) or next airport (departure); empty takes the origin or destination |
| terminal | no | must exist |
| remarks | no | up to 250 characters |

Header names are case-insensitive (spaces and `-` count as `_`); some aliases are accepted (`airline_code`, `origin`, `destination`, `reg`, `eta`, `etd`,
`comment`...). Unknown columns are ignored with a warning, so an exported file can be read back.

Limits: 1 MB, 1000 data rows, UTF-8 (BOM allowed), comma or semicolon (detected from the header line), header row required.

Every row is created through the same creation service and validators as the Create flight API (rules engine, one flight number per
direction and local day, previous/next airport fill, audit, outbox events). A duplicate of an existing flight, or of an earlier row of the
file, is a row error. The whole file runs in one database transaction, with a savepoint per row: a dry run rolls everything back (so rules and
duplicates are checked for real, and no audit row, no outbox message and no flight remains); a real import without `allowErrors` is all or
nothing; with `allowErrors=true` the valid rows are saved and the bad ones skipped.

The response (and the dialog) lists per row: line number, status `ok`, `warning` or `error`, message and the created flight id; plus totals
(rows, ok, errors, created) and a summary. File-level problems (too big, not UTF-8, no header, missing required column, too many rows) are answered
with 400 and a code such as `CSV_TOO_LARGE`, `CSV_NOT_UTF8`, `CSV_NO_HEADER`, `CSV_MISSING_COLUMNS`, `CSV_TOO_MANY_ROWS`.

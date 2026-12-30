# Browser tests (Playwright)

Browser tests of Flight Web and FIDS Web, in `tests/Aero.E2E.Tests`. They run against a **throwaway stack** that a script
starts for the run and removes afterwards. They do not touch your running apps, containers, databases or ports.

They run on your machine only. They are not part of the GitHub workflows, and a plain `dotnet test Aero.slnx` skips them.

## Run them

```powershell
pwsh scripts/e2e/run-e2e.ps1
```

Options:

| Option | What it does |
| --- | --- |
| `-Filter log_in` | Only the tests whose method name contains `log_in`. A value that starts with `/` is an xunit v3 query filter, for example `-Filter '/*/*/FidsWebTests/*'` (one class). |
| `-Headed` | Shows the browser window. |
| `-KeepStack` | Leaves the stack running after the tests so you can open it in a browser or run single tests again. It prints the URLs, a credentials file (dot-source it to load the test variables into your shell) and the command that removes the stack. |
| `-Cleanup <id>` | Removes a stack left by `-KeepStack` or by a run that was killed (closed window, power cut). The id is printed in the first line of every run. |

A full run takes about 4 to 5 minutes, most of it publishing the services and running the migrations. The tests themselves take
about 10 seconds.

### Requirements

* Windows with Docker (Docker Desktop running), the .NET SDK of `global.json`, and PowerShell 7 (`pwsh`).
* The images `postgres:17-alpine` and `rabbitmq:4` (pulled by Docker if they are missing).
* Chromium for Playwright. The script installs it when it is missing (`playwright install chromium`, into the shared
  Playwright cache `%LOCALAPPDATA%\ms-playwright`, about 150 MB the first time). By hand:
  `dotnet build tests/Aero.E2E.Tests -c Release`, then `pwsh tests/Aero.E2E.Tests/bin/Release/net11.0/playwright.ps1 install chromium`.

## How the stack is isolated

Every run has a random id (`k3x9a2`). Everything it makes carries it.

* **Containers**: `aero-e2e-<id>-postgres` and `aero-e2e-<id>-rabbitmq` on random loopback ports (`127.0.0.1:<port>`),
  labelled `aero-e2e=<id>`. No named volumes: PostgreSQL keeps its data in tmpfs; the anonymous volume of the RabbitMQ image is
  removed with the container (`docker rm -f -v`).
* **Secrets**: the database and broker passwords, the JWT keys, the gateway secret, the tenancy encryption key and the passwords of
  the test users are generated at run time. Nothing is read from your Aspire parameters, user secrets, `.env` or NuGet.Config.
  The child processes run with an empty `APPDATA`, so the user secrets of this machine are not found even by the code that asks for them
  explicitly. Environment variables of your shell that could change the configuration (`ConnectionStrings__*`, `Jwt__*`, `ASPNETCORE_*`
  and similar) are not passed on. The script prints no secret; failure messages have them masked.
* **Processes**: Flight API, the gateway, Flight Web and FIDS Web run as `dotnet <dll>` from a temp folder
  (`%TEMP%\aero-e2e-<id>`), built from a copy of `src/` taken at the start (your uncommitted changes are included, your `bin` and `obj`
  are not used, so running apps or Visual Studio cannot lock them). They listen on random loopback ports.
* **Data**: the tenant migrations create the tenant `ZMA` (a Release build seeds only that one). The Flight migrations seed the reference
  data and the users `admin` (all permissions), `operator` and `viewer` (view-only). The FIDS migrations seed the FIDS user `admin`.
  All passwords are random.
* **Links to the outside**: none. Chromium is the only thing that talks to the stack, from your machine.

### The cleanup guarantee

The script ends in a `finally` block, so the cleanup also runs after a failed step, a failing test and Ctrl+C. It then
1. kills the process trees it started (by the process ids it recorded), 
2. removes the containers that carry its own label `aero-e2e=<id>` (`docker rm -f -v`), and
3. deletes its temp folder.

It never uses `docker prune`, never stops a container, process or volume it did not start, and removes nothing outside its own temp folder.
Only a hard kill of the script itself (window closed, power cut) can leave something behind; `-Cleanup <id>` removes that.
Containers left behind can also be found with `docker ps -a --filter label=aero-e2e`.

Failure screenshots go to `test-results/e2e/<id>/` at the repository root (git-ignored).

## Where the tests are

```
tests/Aero.E2E.Tests
  Support/       E2EFact, the browser fixture, E2ETestBase, LoginPage, FlightApi (test data through the API), Blazor wait helper
  Flight/        FlightWebTests + page objects of Flight Web (FlightPages.cs)
  Fids/          FidsWebTests  <- the FIDS template
```

Every test is a `[E2EFact]`. Without a stack (the environment variable `AERO_E2E_FLIGHT_WEB_URL` is not set) it is **skipped**, not failed,
so `dotnet test Aero.slnx` stays fast and needs no Docker or browser. The attribute also adds the trait `Category=E2E`.
The project references no `src` project; it only talks to the apps through the browser (and the Flight API for test data).

## Add a test

### A FIDS test (copy this)

Create `tests/Aero.E2E.Tests/Fids/MyFidsTests.cs`:

```csharp
namespace Aero.E2E.Tests.Fids;

public sealed class MyFidsTests(BrowserFixture browser) : E2ETestBase(browser)   // E2ETestBase gives you Page and a screenshot on failure
{
    [E2EFact]                                                                     // not [Fact]: skipped when there is no stack
    public async Task Admin_can_open_the_field_mappings_page()
    {
        // 1. Arrange: data that FIDS needs. Flights come from Flight (over RabbitMQ), so create them through the Flight API.
        //    A reasonable wait for the data to arrive is part of the test (see Admin_flights_page_lists_a_flight_created_in_Flight).
        // var flight = await FlightApi.CreateArrivalAsync();

        // 2. Sign in. FIDS has its own admin user; the form is the same as Flight Web's.
        await new LoginPage(Page, E2EEnvironment.FidsWebUrl).LoginAsync(E2EEnvironment.FidsAdmin);

        // 3. Go to the page and wait until Blazor has connected, or the first click is lost.
        await Page.GotoAsync($"{E2EEnvironment.FidsWebUrl}/admin/field-mappings");
        await Page.WaitForBlazorAsync();

        // 4. Act and assert with locators that wait (Assertions.Expect retries for up to 15 seconds).
        await Assertions.Expect(Page.GetByRole(AriaRole.Heading, new() { Name = "Field Mappings" })).ToBeVisibleAsync();
    }
}
```

FIDS pages are under `src/Fids/Aero.Fids.Web/Pages/Admin/` (route in the `@page` line at the top of each file). The screen designs and the
display boards (`/` with a display client) can be tested the same way. The admin pages need the `Admin` role, which the seeded `admin` user has.

### A Flight test

Same shape, with `E2EEnvironment.FlightWebUrl` and the Flight users:

```csharp
namespace Aero.E2E.Tests.Flight;

public sealed class MyFlightTests(BrowserFixture browser) : E2ETestBase(browser)
{
    [E2EFact]
    public async Task Admin_opens_a_flight()
    {
        var flight = await FlightApi.CreateArrivalAsync();                          // data through the API, not through the form
        await new LoginPage(Page, E2EEnvironment.FlightWebUrl).LoginAsync(E2EEnvironment.FlightAdmin);   // or FlightViewer for view-only

        var detail = new FlightDetailPage(Page);                                    // page objects are in Flight/FlightPages.cs
        await detail.GotoAsync("arrival", flight.Id);

        await Assertions.Expect(detail.FlightDate).Not.ToHaveValueAsync("");
    }
}
```

Test users: `E2EEnvironment.FlightAdmin` (everything), `E2EEnvironment.FlightViewer` (view-only), `E2EEnvironment.FidsAdmin`.
The tenant is `E2EEnvironment.Tenant` (`ZMA`); the login helper fills the tenant box when there is more than one tenant.

### Login helper

`new LoginPage(Page, baseUrl)`:

* `LoginAsync(credentials)`: opens `/login`, signs in, waits until the page has left the login page.
* `GotoAsync()` + `SubmitAsync(credentials)`: when the outcome is not "signed in" (a wrong password).
* `Username`, `Password`, `ErrorAlert`: locators.

### Locators: advice

1. Prefer what a user sees: `GetByRole` (button, heading, row, columnheader), `GetByLabel` (every MudBlazor field has a real
   `<label>`: `GetByLabel("Flight Number")`), `GetByText`. They survive layout changes.
2. A test id is better than CSS when nothing user-visible identifies an element. `data-testid` works with `GetByTestId` (the app has no
   test ids yet; add `data-testid="..."` to the Razor markup when you need one).
3. Icon-only buttons (Save, Delete, refresh) have no name. `FlightPages.cs` finds them by the path of their Material icon
   (`IconButtons.Save`). Add an `AriaLabel` to the button in the Razor file if you can; then `GetByRole(Button, Name = ...)` works.
4. Avoid MudBlazor CSS classes and generated ids (`mudinput1a2b`); they change.
5. **Wait for Blazor.** Pages render on the server first and become interactive when the SignalR circuit connects. Clicks and typing before
   that are lost without an error. Call `await Page.WaitForBlazorAsync()` after every `GotoAsync` of an interactive page (LoginPage does it for you).
6. Never `Thread.Sleep` or fixed delays. Use `Assertions.Expect(locator)...` (it retries) or `locator.WaitForAsync()`. The one allowed wait
   is for data that arrives over RabbitMQ; poll for it with a limit, as the FIDS flights test does.
7. Masked and searchable inputs: `FillAsync("10:30")` works for the time boxes. For the lists with a search box (carrier, airports) type with
   `PressSequentiallyAsync` and click the row (`CreateFlightPage.PickAsync`).
8. Flight numbers must be unique per day: use `FlightApi.NewFlightNumber()`.
9. A test must not depend on another test. Create what you need at the start (through the API), sign in with a fresh browser context
   (every test gets one).

## How workers should use it to verify a screen

After changing a Flight Web or FIDS Web screen:

1. Add or adapt a test for the screen (a few lines, see above).
2. Run `pwsh scripts/e2e/run-e2e.ps1 -Filter <part of the test name>`.
3. To look at the screen yourself (screenshots, `-Headed`), use `-KeepStack`, open the printed URL, and remove the stack with
   `-Cleanup <id>` when you are done. Do not leave stacks running.
4. A failing test saves `test-results/e2e/<id>/<test name>.png`.

Several people and agents can run the script at the same time: ids, container names and ports are unique per run.
The only shared thing is the Playwright browser cache and the NuGet cache.

## Known limits

* The stack is a Release build with the default (empty) configuration, so Development-only behaviour (detailed errors, the `/health`
  endpoints) is not there.
* Scanner, the Text Message Parser and the Aspire dashboard are not started. The gateway routes to them answer 502.
* The first requests to a freshly started Flight API are slow (the first Flight Web calls retry once or twice); the script waits for
  the login pages, which go through gateway and API, before it runs the tests.

# PhotoBooth — project guide

Portfolio mini project: a self-service photo booth kiosk for Windows (.NET 8, WPF, MVVM). It demonstrates
desktop development, peripheral integration (webcam, printer) and clean, testable architecture.
It is **not** a client project and is **not** production-tested. Never claim real-world deployment.

## Working agreement
- Work milestone by milestone. After each: build, run tests, summarize, **stop for review**.
- Ask before adding any NuGet dependency that is not listed under "Approved packages".
- Small commits with clear messages. Never commit photos, databases, logs, settings files, or secrets.
- No copyrighted or branded assets; placeholder artwork must be original.

## Build / test / run
```powershell
dotnet build PhotoBooth.sln
dotnet test PhotoBooth.sln
dotnet run --project src/PhotoBooth.App                          # real webcam, index 0
dotnet run --project src/PhotoBooth.App -- --camera-index 2      # pick another camera
dotnet run --project src/PhotoBooth.App -- --fake                # no hardware: moving test pattern, simulated printer
dotnet run --project src/PhotoBooth.App -- --pdf-dir C:\temp\prints   # print to PDF files (Microsoft Print to PDF)
dotnet run --project src/PhotoBooth.App -- --printer "Name"      # a specific installed printer (default: Windows default)
dotnet run --project src/PhotoBooth.App -- --data-dir C:\temp\pb # PIN file + prints here instead of %LocalAppData%\PhotoBooth
dotnet run --project src/PhotoBooth.App -- --kiosk               # fullscreen, topmost, no developer panel
```
`--printer`/`--pdf-dir` win over `--fake`, so the fake camera can be combined with real printing.
First start asks for an operator PIN (4-8 digits); the attendant types it on the pad to confirm each payment.
The "Admin" button (Idle screen) opens the dashboard with the same PIN.
- Data folder (`%LocalAppData%\PhotoBooth` or `--data-dir`): `photobooth.db` (SQLite: sessions, settings, template
  preferences), `operator-pin.json`, `strips\yyyy-MM\*.png` (paid strips), `prints\*.pdf` (PDF printer).
- Environment: only .NET SDK 10 is installed, projects target `net8.0` (runtimes 8.0.x are installed).
  `dotnet new` templates only offer net10.0, so csproj files are written by hand.
- Logs: `%LocalAppData%\PhotoBooth\logs\photobooth-<date>.log` (Serilog, rolling daily, 14 files).
- Cameras: OpenCV indices are not named. On the dev machine indices 0 and 1 opened but returned near-black
  frames and index 2 returned a normal image, so use `--camera-index 2` there. The strip renderer, template
  repository, printing service and PIN payment are real (M3, M4).
- Print testing without a printer: "Microsoft Print to PDF" is installed on the dev machine. Jobs for it are written
  silently to `<data-dir>\prints\strip-<time>-<session>.pdf` (never a Save As dialog).
- `dotnet run --project tools/PrintCheck -- templates <folder>` prints one strip to PDF and checks page count, page
  size and that the strip is drawn at true 2 x 6 in.
- UI can be driven headlessly with UI Automation (PowerShell `System.Windows.Automation`, `InvokePattern` on
  buttons by name) — used to verify M2 flows without screenshots. Do not screenshot the webcam preview.

## Solution layout
```
PhotoBooth.sln
Directory.Build.props        shared C# settings (nullable, implicit usings)
Directory.Packages.props     central package versions (CPM)
src/PhotoBooth.Core            net8.0           domain, interfaces, state machine, controller. NO UI/hardware deps
src/PhotoBooth.Infrastructure  net8.0-windows   fakes now; webcam, printing, Skia, SQLite later
src/PhotoBooth.App             net8.0-windows   WPF, view models, DI composition root
tests/PhotoBooth.Tests         net8.0-windows   xUnit
templates/<id>/                template.json + overlay.png/logo.png (copied next to the App exe)
tools/TemplateAssetGenerator   not in the sln; redraws the placeholder PNGs in templates/
tools/SampleStripRenderer      not in the sln; renders docs/samples/*.png from drawn stand-in photos
tools/PrintCheck               not in the sln; prints a sample strip to PDF and verifies the result
docs/samples/                  templates.png, filters.png (no real people, no third-party images)
```
```powershell
dotnet run --project tools/TemplateAssetGenerator -- templates
dotnet run --project tools/SampleStripRenderer -- templates docs/samples
```

## Architecture decisions
1. **Core is pure.** Only `Microsoft.Extensions.Logging.Abstractions` is allowed. Enforced by
   `CoreArchitectureTests` (assembly references + csproj contents). Core targets plain `net8.0`.
2. **Rendering lives in Infrastructure.** Core owns the layout engine (template + shots -> slot rectangles),
   `IStripRenderer`, and filter definitions; the SkiaSharp renderer is in Infrastructure. Keeps native
   binaries out of Core.
3. **State machine is a pure transition table** (`SessionStateMachine`). Invalid triggers are rejected, never
   thrown. Every non-Idle state has an exit to Idle (tested by graph search). Failures return to Idle with a
   `SessionOutcome`; there is no stuck "error" state.
4. **`SessionController` orchestrates devices + timers + state machine.** It guarantees return to Idle on any
   failure (camera, printer, renderer, payment, timeout, unhandled exception). One `SessionSummary` is raised per
   session on return to Idle (`SessionEnded`) — M5 persists these.
5. **Time is injected** (`TimeProvider`); tests use `ManualTimeProvider` (no sleeping, deterministic timers).
6. **Money is integer minor units** (`long PriceMinor`) so SQLite/EF aggregation is exact.
7. **Devices throw `CameraException` / `PrinterException`**; controller converts any other exception from a
   device into the same failure path.
8. **Capture/print timeouts** are operation timeouts in the controller (Capturing and Printing have no
   inactivity timer); guest-facing screens (payment, review, choose, preview) use the inactivity timer.
9. **Paid session that fails to print**: retried `PrintRetries` times, then Idle with outcome `PrinterError`
   and `Paid = true` — shown in the admin view for manual handling.
10. **Secrets**: the operator PIN is stored as a salted PBKDF2-SHA256 hash in `operator-pin.json` under the data
    folder (`%LocalAppData%\PhotoBooth` by default), set on first run. No default PIN in source. It guards the
    touchscreen; it is not protection against someone with file access (4-8 digits can be brute-forced offline).
11. **Webcam = `WebcamCameraProvider` over an `IVideoSource` seam.** OpenCV (`OpenCvVideoSourceFactory`, DirectShow,
    MJPG, 1280x720) sits behind `IVideoSource`/`IVideoSourceFactory`, so the threading, warm-up and disconnect
    logic is unit-tested with a scripted source. While previewing, one read thread keeps the newest full-res
    frame; preview frames are decimated to <=640 px and throttled to 20 fps; `CaptureStillAsync` returns the
    first frame that arrives after the call (never a stale one). 10 warm-up frames are dropped after opening.
    50 consecutive failed reads = `Faulted` (once), the device is released. Stopping the preview releases the
    camera (light off), so a retake re-opens it (~1.5 s).
12. **Preview is mirrored in the UI only** (`ScaleTransform`); stills are saved un-mirrored.
13. **Preview frames never queue**: the view model drops a frame while the UI is still busy with the last one.
14. **Fakes live in Infrastructure/Fakes** (`FakeCameraProvider`, `FakePrinterService`, `MockPaymentProvider`,
    `FakeStripRenderer`) and are used by both tests and the app's "no hardware" mode.

15. **Layout engine and filters are pure Core code.** `LayoutEngine.Compute(template, shotCount, now)` turns a
    template into slot rectangles, logo and resolved text; `PixelFilters.Apply` works on BGRA bytes;
    `CoverCrop` picks the centred crop. Skia only draws what Core computed (`SkiaStripRenderer` in Infrastructure).
16. **Template format**: `templates/<id>/template.json`, folder name must equal `id` (`^[a-z0-9][a-z0-9-]{0,39}$`).
    Slots are either explicit (`slots`) or generated (`layout`: count, margin, gap, topReserve, bottomReserve,
    cornerRadius); exactly one of the two. 3 or 4 slots, inside the 600x1800 canvas, no overlap. Auto layout hands
    leftover pixels one each to the first slots. Colours are `#RGB`, `#RRGGBB` or `#AARRGGBB`; text supports
    `{date}` and `{time}`. JSON allows comments and trailing commas, rejects unknown properties (a typo is an
    error, not silently ignored) and uses string enums. Asset paths must stay inside the template folder.
17. **One bad template never hides the others**: `JsonTemplateRepository` skips it and lists the reason in
    `LoadErrors`. The choose screen only lists templates whose slot count equals `BoothSettings.ShotCount`.
18. **Filters run on the slot-sized tile**, after the crop is scaled, so they act on the printed pixels; frame,
    logo and text are never filtered. B&W = Rec.601 luma; sepia = the standard matrix; vintage = 45% original +
    55% sepia, faded blacks, vignette.
19. **Output is a PNG with a pHYs chunk (300 DPI)**, written by `PngMetadata` (own CRC32, covered by tests that
    compare against a bit-by-bit reference). A PNG without IEND is rejected as truncated.
20. **Placeholder art is drawn in code** (`tools/TemplateAssetGenerator`), so it is original. A test fails if
    `templates/` contains any file other than `template.json`, `overlay.png` and `logo.png`.
21. **Choosing counts as activity**: picking a template or filter calls `SessionController.NotifyActivity()`, so a
    guest who is still deciding is not timed out.

22. **Payment = operator PIN.** `ManualPinPaymentProvider` (Infrastructure) over `OperatorPinService` (Core/Security,
    shared with the M5 admin login). 5 wrong PINs lock the pad for 30 s; the lockout is in memory (restart resets it)
    and survives across sessions. An empty entry does not count as a guess. PIN rules: `PinPolicy`; hashing: `PinHasher`
    (hash cost is stored with the credential). A damaged PIN file is an error shown to the operator, never "no PIN".
23. **Printing decisions are pure Core** (`PrintPlanner`): exact 2x6 paper if the driver has it, else the smallest
    paper that holds the strip (4x6 on Microsoft Print to PDF), strip centred at true size; shrink only if the page is
    too small. `SystemPrinterService` makes the decisions, `IPrintBackend`/`GdiPrintBackend` (System.Drawing.Printing)
    only carries them out, so the service is tested with a scripted backend.
24. **PDF printer = file printer**: the service picks the file name and waits until the PDF exists and is closed;
    "success" without a file is a `PrinterException`. A cancelled job is never reported as printed.
25. **Infrastructure uses `UseWindowsForms`** only to get `System.Drawing.Printing` (part of the Windows desktop
    framework, no NuGet). It also drops the implicit `System.IO` using, so the csproj adds it back.

26. **Storage = one SQLite file via EF Core**, schema made with `EnsureCreated` (no migrations in the MVP; a schema
    change means deleting `photobooth.db`). `SqliteBoothStore` implements `ISessionStore`, `IBoothSettingsStore` and
    `ITemplatePreferencesStore`, with a short-lived context per call. Times are Unix ms (SQLite cannot compare
    `DateTimeOffset`); settings are one JSON row so new settings need no schema change.
27. **Reports are computed in Core** (`SalesReport`) from the sessions of the period, not in SQL: local days of the
    booth, empty days listed, revenue = every paid session (including paid ones that failed to print, which are
    counted as "not printed" / CHECK). One currency, no conversion.
28. **`SessionRecorder`** listens to `SessionEnded`, keeps the strip PNG of paid sessions (`FileStripArchive`) and
    stores the session; failures are logged and never reach the guest.
29. **Settings changes apply from the next session** (`SessionController.ApplySettings`); a running session keeps its
    own. Saved settings that no longer validate fall back to defaults at startup.
30. **Template preferences** (enabled, default, text lines) are applied by `PreferredTemplateRepository` (renderer) and
    `TemplatePreferences.ForGuests` (choose screen: enabled, right photo count, default first). Only text that differs
    from the template file is stored. The admin dashboard is a full-window overlay; it opens only from Idle.

31. **Kiosk mode is a window, not a lockdown** (`--kiosk`): borderless, maximised, topmost, developer panel and device
    lines hidden (`MainViewModel.ShowDeveloperInfo`), touch press-and-hold off. Shell lockdown (Assigned Access) is out
    of scope and listed under Limitations in the README.
32. **Admin auto-lock**: the dashboard closes after 2 min without mouse/touch/key input (`AdminViewModel.AutoLockAfter`,
    `TimeProvider` timer posted back to the UI thread). "Exit app" in the dashboard is the operator's way out of kiosk mode.
33. **Startup failures** (DI, database, data folder) are logged as Fatal and shown in a message box with the log folder,
    then the app exits with code 1. After startup, unhandled exceptions still return the session to Idle.

## Key interfaces (Core)
`ICameraProvider`, `IPrinterService`, `IPaymentProvider`, `IStripRenderer`, `ITemplateRepository`.
A DSLR camera provider must be addable without changing Core.

## Session flow
`Idle -> AwaitingPayment -> Capturing -> Review -> ChooseTemplateAndFilter -> Preview -> Printing -> ThankYou -> Idle`
Exits to Idle: `Cancel`, `InactivityTimeout`, `CameraDisconnected` (Capturing), `PrinterError` (Printing),
`UnhandledError` (any state). Guests cannot cancel while Printing.

## Approved packages
CommunityToolkit.Mvvm, Microsoft.Extensions.DependencyInjection, Microsoft.Extensions.Logging.Abstractions,
Serilog, Serilog.Sinks.File, Serilog.Extensions.Logging, Microsoft.NET.Test.Sdk, xunit,
xunit.runner.visualstudio.
Added in M2: OpenCvSharp4 + OpenCvSharp4.runtime.win (4.13.0.20261107, Infrastructure only).
Added in M3: SkiaSharp 4.157.0 (Infrastructure only, plus the two tools).
Added in M5: Microsoft.EntityFrameworkCore.Sqlite 8.0.11 (Infrastructure only).
Approved but not used: Microsoft.EntityFrameworkCore.Design (no migrations yet).
Deliberately not used: Moq, FluentAssertions, Generic Host, OpenCvSharp WPF extensions.

## Milestones
- [x] **M1** Solution skeleton, DI, CLAUDE.md, state machine + controller + tests with fake devices, minimal WPF harness
- [x] **M2** Webcam preview + capture in WPF, countdown overlay, retake (single shot or all)
- [x] **M3** Layout engine, JSON templates (4 samples), filters, render 600x1800 PNG, choose + preview screens, tests
- [x] **M4** Printing service (2x6 in) + print-to-PDF verification, manual PIN payment flow
- [x] **M5** SQLite storage + admin dashboard (PIN-protected), settings
- [x] **M6** Kiosk polish (fullscreen, touch, inactivity), error handling, README, demo GIF instructions

## Test status
M1: 96 tests (state machine transitions + failure paths, controller flows against fakes, Core purity guard).
M2: 124 tests (+ webcam provider with a scripted device, frame scaler, provider + controller together).
M3: 302 tests (+ layout engine, template validator, cover crop, colours, pixel filters, JSON repository, PNG
metadata, Skia renderer pixel checks, every shipped template x every filter).
M4: 383 tests (+ print planner, PIN policy/hasher/service/lockout, PIN provider with the real controller, PIN file
store, printing service with a scripted backend, one real print to Microsoft Print to PDF that ends early when that
printer is not installed). Driven with UI Automation: first-run PIN setup (short PIN blocked, mismatch rejected),
wrong PIN then right PIN, full session to a PDF, PIN survives a restart, lockout, a missing printer ends at Idle with
"printing failed" after 3 attempts, and one session with the real webcam (index 2) into a PDF. The PDF is a 4 x 6 in
page with the strip at 2 x 6 in, centred. Not verified: a physical printer (hard margins, paper/ink status).
M5: 397 tests (+ sales report by day/month/local time, template preferences, SQLite store round trips, session
recorder + strip archive, settings applied from the next session). Kept deliberately light (MVP): one smoke run of
the app (admin PIN login, dashboard, back to the booth); the admin tabs were not clicked through by automation.
Not covered by unit tests: the admin view model and XAML, `GdiPrintBackend` beyond that PDF test, `OpenCvVideoSource` itself and the WPF view (checked by hand / UI Automation).
M6: 397 tests (no new unit tests: kiosk mode, auto-lock and the startup dialog live in the App project, which the test
project does not reference). One smoke run in `--fake --kiosk`.
M3 screens were driven with UI Automation in `--fake` mode: pay, 4 shots, choose Sunset + Sepia, preview
(strip shown at 1:3), Change keeps the choice, Film Night + Vintage, Print, Thank you, back to Idle. A 4-shot booth
lists 3 templates (the 3-slot "Mint Trio" is hidden). A render takes about 200 ms.
Real-webcam check done on the dev machine: 4 stills at 1280x720 through the full UI flow. Physically unplugging
the camera mid-session has NOT been tried on real hardware (only simulated).

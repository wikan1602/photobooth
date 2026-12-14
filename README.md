# PhotoBooth

A self-service photo booth kiosk for Windows (.NET 8, WPF, MVVM), built as a portfolio project to practise
desktop development, peripheral integration (webcam, printer) and clean, testable architecture.

> **This is a portfolio/learning project.** It has not been deployed or tested in a real-world setting, and it has
> never driven a physical photo printer. See [Limitations](#limitations).

![A full session in fake mode: payment PIN, countdown, template and filter, strip preview, admin dashboard](docs/demo.gif)

*Recorded with `--fake`: a moving test pattern stands in for the webcam and the printer is simulated.*

## What it does

1. **Start**: the guest taps *Start*.
2. **Pay**: the attendant takes the cash and confirms with the operator PIN on the on-screen pad. There is no
   payment gateway.
3. **Shoot**: a live, mirrored webcam preview with a countdown takes 3 or 4 photos.
4. **Review**: retake one photo or all of them.
5. **Choose**: pick a template and a filter (none, black & white, sepia, vintage).
6. **Preview**: see the rendered 2 x 6 in strip (600 x 1800 px, 300 DPI PNG).
7. **Print**: the strip goes through the Windows printing system at true size, then a thank-you screen and back
   to the start.

Every screen times out back to the start, and every failure ends there too. A disconnected camera, a printer
error, a declined payment or an unhandled exception never leaves the booth stuck. A PIN-protected **Admin**
dashboard shows sessions and revenue per day and month and flags paid sessions that failed to print. It also
manages templates (enable, default, text lines) and booth settings (price, photos per session, timers).

## Architecture

```mermaid
flowchart LR
    subgraph App["PhotoBooth.App (WPF, net8.0-windows)"]
        Views["Views (XAML)"] --> VMs["View models<br/>MainViewModel, AdminViewModel"]
        DI["Composition root<br/>App.xaml.cs + StartupOptions"]
    end

    subgraph Core["PhotoBooth.Core (net8.0, no UI / hardware)"]
        Controller["SessionController"] --> SM["SessionStateMachine<br/>(pure transition table)"]
        Controller --> Ports["ICameraProvider · IPaymentProvider<br/>IStripRenderer · IPrinterService"]
        Layout["LayoutEngine · PixelFilters<br/>PrintPlanner · SalesReport"]
        Pins["OperatorPinService<br/>(PBKDF2)"]
        Recorder["SessionRecorder"]
    end

    subgraph Infra["PhotoBooth.Infrastructure (net8.0-windows)"]
        Webcam["WebcamCameraProvider<br/>(OpenCvSharp)"]
        Skia["SkiaStripRenderer<br/>(SkiaSharp)"]
        Print["SystemPrinterService<br/>(System.Drawing.Printing)"]
        Pay["ManualPinPaymentProvider"]
        Store["SqliteBoothStore<br/>(EF Core SQLite)"]
        Tmpl["JsonTemplateRepository"]
        Fakes["Fakes: camera, printer, payment"]
    end

    VMs --> Controller
    VMs --> Pins
    DI -.registers.-> Infra
    Webcam -.implements.-> Ports
    Skia -.implements.-> Ports
    Print -.implements.-> Ports
    Pay -.implements.-> Ports
    Fakes -.implements.-> Ports
    Skia --> Layout
    Print --> Layout
    Recorder --> Store
```

- **Core is pure.** It holds the domain, the state machine, the controller, layout maths, filters, print
  planning, reports and PIN hashing. Its only dependency is `Microsoft.Extensions.Logging.Abstractions`, and a test
  enforces that.
- **Infrastructure** does the hardware and file work: OpenCV webcam, SkiaSharp rendering, GDI printing, SQLite,
  the PIN file and JSON templates. Each piece sits behind a Core interface. A DSLR camera provider can be added
  without touching Core.
- **App** is WPF + CommunityToolkit.Mvvm with Microsoft.Extensions.DependencyInjection. Logging is Serilog to rolling
  files.
- **Time is injected** (`TimeProvider`), so countdowns, timeouts and lockouts are tested without sleeping.

The session flow:

```mermaid
stateDiagram-v2
    [*] --> Idle
    Idle --> AwaitingPayment: Start
    AwaitingPayment --> Capturing: Paid
    Capturing --> Review: all photos taken
    Review --> Capturing: Retake
    Review --> ChooseTemplateAndFilter: Looks good
    ChooseTemplateAndFilter --> Preview
    Preview --> ChooseTemplateAndFilter: Change
    Preview --> Printing: Print
    Printing --> ThankYou: printed
    ThankYou --> Idle
    AwaitingPayment --> Idle: cancel / timeout / declined
    Capturing --> Idle: camera error
    Printing --> Idle: printer error (after retries)
```

The design decisions (30 of them, each with the reason) are in [CLAUDE.md](CLAUDE.md#architecture-decisions).

## Project layout

```
src/PhotoBooth.Core             domain, state machine, controller, layout, filters, reports, PIN hashing
src/PhotoBooth.Infrastructure   webcam, renderer, printing, SQLite, PIN file, templates, fakes
src/PhotoBooth.App              WPF views and view models, DI composition root
tests/PhotoBooth.Tests          xUnit tests
templates/<id>/                 template.json + overlay.png / logo.png (copied next to the exe)
tools/                          asset generator, sample-strip renderer, PDF print check (not in the sln)
docs/samples/                   sample pictures (drawn stand-in photos, no real people)
```

## Running it

Requirements: Windows 10/11 and the .NET 8 Desktop runtime. Building needs a .NET 8 SDK or newer.

```powershell
dotnet build PhotoBooth.sln
dotnet test PhotoBooth.sln
```

| Command (after `dotnet run --project src/PhotoBooth.App --`) | What it does |
|---|---|
| *(nothing)* | real webcam (index 0), Windows default printer |
| `--camera-index 2` | another webcam (OpenCV indices are not named, so try 0, 1, 2...) |
| `--fake` | no hardware: moving test-pattern camera and a simulated printer |
| `--pdf-dir C:\temp\prints` | print to PDF files with *Microsoft Print to PDF* |
| `--printer "Name"` | a specific installed printer |
| `--data-dir C:\temp\pb` | keep the database, PIN file and strips there |
| `--kiosk` | borderless fullscreen on top, no developer panel |

Flags combine. `--printer` and `--pdf-dir` win over `--fake`, so `--fake --pdf-dir .\prints` uses the test-pattern
camera with real PDF printing.

**First start** asks for an operator PIN (4–8 digits). The attendant types it to confirm each payment, and it also
opens the Admin dashboard. Five wrong PINs lock the pad for 30 seconds. The PIN is stored as a salted PBKDF2 hash,
never in plain text.

**Data folder** (`%LocalAppData%\PhotoBooth`, or `--data-dir`):
- `photobooth.db` holds sessions, settings and template preferences.
- `operator-pin.json` holds the PIN hash.
- `strips\yyyy-MM\` keeps the strips of paid sessions.
- `prints\` holds the PDF prints.

Logs are in `%LocalAppData%\PhotoBooth\logs`.

### Kiosk mode

`--kiosk` makes the window borderless, maximised and always on top. It also hides the developer panel and the
device lines, and turns off touch press-and-hold, so a long tap is not a right-click. The Admin dashboard locks
itself after 2 minutes without input. It has an **Exit app** button, which is the operator's way out
(Alt+F4 still works with a keyboard).

```powershell
dotnet run --project src/PhotoBooth.App -- --kiosk --camera-index 2 --pdf-dir C:\temp\prints
```

### Testing printing without a printer

Windows ships with **Microsoft Print to PDF**. With `--pdf-dir`, every print is saved silently as
`strip-<time>-<session>.pdf` in that folder, with no Save As dialog. The app waits until the file exists before
it reports success. The driver has no 2 x 6 in paper, so the strip is centred at true size on a 4 x 6 in page.
With a printer that offers 2 x 6 in, it fills the page.

A check tool prints one strip and verifies the PDF (1 page, 4 x 6 in, strip drawn at 2 x 6 in):

```powershell
dotnet run --project tools/PrintCheck -- templates C:\temp\print-check
```

## Templates and filters

Templates are folders under [`templates/`](templates). Each one holds a `template.json`, plus an optional
`overlay.png` and `logo.png`. Slots are either listed explicitly or generated from a few layout numbers. Text lines
can use `{date}` and `{time}`. A template with a mistake (a typo in a property, overlapping slots, an asset path
outside its folder) is skipped with a reason in the log, and the other templates still load. Four samples ship with
the app. Their artwork is drawn in code (`tools/TemplateAssetGenerator`), so it is original.

Filters touch only the photos, never the frame or the text.

![The four sample templates](docs/samples/templates.png)

![The four filters on the Classic template](docs/samples/filters.png)

The sample pictures use drawn stand-in "photos". Regenerate them with
`dotnet run --project tools/SampleStripRenderer -- templates docs/samples`.

## Tests

There are about 400 xUnit tests. They cover:
- state machine transitions and the failure paths (a graph search checks that every state can reach Idle)
- the controller flows against fake devices
- the webcam provider with a scripted video source
- the layout engine, the template validator, the filters and the PNG metadata
- the Skia renderer, checked pixel by pixel
- print planning, and the printing service with a scripted backend
- PIN hashing and lockout
- sales reports and the SQLite store

One test prints a real PDF when *Microsoft Print to PDF* is installed, and returns early otherwise. The UI flows were
also driven with Windows UI Automation during development.

## Recording a demo GIF

To re-record [docs/demo.gif](docs/demo.gif), use fake devices and a throw-away data folder, so no real faces or real sales end up in the recording:

```powershell
dotnet run --project src/PhotoBooth.App -- --fake --kiosk --data-dir $env:TEMP\pb-demo
```

1. Set a demo PIN on first start (for example `2468`; it lives only in that temp folder).
2. Start a screen recorder. The Windows Snipping Tool (`Win+Shift+R`) records the screen to MP4. ScreenToGif
   records straight to GIF.
3. Walk through one session: Start, PIN, four shots, Looks good, pick a template and filter, Preview, Print, Thank you.
   Then open Admin to show the session in the dashboard.
4. Convert and shrink the clip, for example with ffmpeg:
   ```powershell
   ffmpeg -i demo.mp4 -vf "fps=12,scale=960:-1:flags=lanczos" -loop 0 docs/demo.gif
   ```
5. Delete `$env:TEMP\pb-demo` afterwards.

Do not record with the real webcam unless everyone in the frame has agreed to be in a public repository.

## Limitations

- **No physical printer tested.** Printing was verified only with *Microsoft Print to PDF*. Hard margins, paper
  and ink status, and dye-sub photo printer drivers are untested.
- **Not a locked-down kiosk.** `--kiosk` is a fullscreen window, not Windows Assigned Access or a shell
  replacement. Alt+Tab, Ctrl+Alt+Del and the Windows key still work. A real deployment would use Assigned Access
  or similar.
- **Payment is manual.** The attendant confirms cash with a PIN. There is no card reader or payment gateway, and
  there are no receipts.
- **The PIN guards the touchscreen, not the files.** A 4–8 digit PIN hash can be brute-forced offline by someone
  with file access. The 5-attempt lockout is held in memory and resets on restart.
- **No database migrations.** The schema is created with `EnsureCreated`. After a schema change you have to delete
  `photobooth.db`.
- **One booth, one currency.** There is no sync between booths, no cloud upload and no currency conversion.
- **Camera hot-unplug** was only simulated in tests. Physically unplugging a webcam mid-session was not tried.
- **Webcam indices** are OpenCV numbers, not device names, so the right one is found by trial (`--camera-index`).

## Assets

All artwork in `templates/` and `docs/samples/` is drawn in code by the tools in `tools/`. There are no
third-party images, fonts or brand assets.

## License

[MIT](LICENSE). Third-party packages keep their own licences.

# PhotoBooth

A self-service photo booth kiosk for Windows, built as a portfolio project to practise .NET desktop
development, peripheral integration (webcam, printer) and clean, testable architecture.

> **Status: work in progress (milestone 2 of 6).** This is a learning/portfolio project. It has not been
> deployed or tested in a real-world setting.

The full README (architecture diagram, how to run with a webcam or fake devices, how to print-test with
*Microsoft Print to PDF*, limitations) is written in milestone 6. See [CLAUDE.md](CLAUDE.md) for the
architecture decisions and the milestone checklist.

## Quick start

```powershell
dotnet build PhotoBooth.sln
dotnet test PhotoBooth.sln
dotnet run --project src/PhotoBooth.App                       # webcam (index 0)
dotnet run --project src/PhotoBooth.App -- --camera-index 2   # a different camera
dotnet run --project src/PhotoBooth.App -- --fake             # no hardware needed
```

Requires the .NET 8 runtime (Desktop) on Windows. At this milestone the app can take a session's photos with
a live preview and countdown, and retake any of them. Template, filter, printing and payment screens are
still stand-ins (see the developer tools panel).

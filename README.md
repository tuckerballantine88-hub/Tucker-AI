# Tucker AI — The Ultimate NFL Intelligence System

**Know the game. Understand the numbers. Find the opportunities.**

Tucker AI is a professional Windows 11 desktop application (C# / WinUI 3, .NET 8)
for NFL research, statistical prediction, Monte Carlo simulation, and read-only
Kalshi market intelligence. Tucker — a friendly original white character — is the
app's AI assistant and notification companion.

Tucker AI never places bets, submits Kalshi orders, or executes transactions of
any kind. All decisions remain with the user.

## Installing

1. Download `TuckerAI-Setup-1.0.1.exe` from the Releases page:
   https://github.com/tuckerballantine88-hub/Tucker-AI/releases/latest
   (every green build on `main` refreshes that release asset, and tagged
   builds publish their own `v*` release).
2. Run the installer. It installs to Program Files, creates Start Menu and
   desktop shortcuts, and registers an uninstaller.
3. Launch Tucker AI from the desktop shortcut. The first launch starts a 9-step
   guided onboarding.

The build is self-contained (.NET runtime and Windows App SDK are bundled) —
no Python, no extra installs required.

## Optional: local AI

Tucker's assistant runs locally through [Ollama](https://ollama.com). Install
Ollama, run `ollama pull llama3.1:8b` (pick a smaller model on machines with
under 16 GB RAM), then press *Detect now* in Settings. Without Ollama, Tucker
answers in Guide Mode — grounded strictly in the app's real data. The underlying
model is identified in About; "Tucker AI" is the assistant identity.

## What's inside

- 15-section navigation: Home command center, Live Games, Schedule, Game Center,
  Players, NFL Intelligence, Top Picks, Simulation Lab, What-If Lab, Kalshi
  Markets, Live Betting Intelligence, Prediction History, Performance Center,
  Tucker Chat, Settings.
- Statistical engine (documented assumptions, seeded and reproducible):
  leakage-safe team ratings from nflverse history, usage-based player projections,
  correlated Monte Carlo game simulation (shared game-environment factor, game
  script, injury redistribution of target/carry shares), threshold probabilities,
  Wilson confidence intervals, Brier/log-loss calibration.
- Data (free, public, attributed): ESPN public API (scores, schedule, injuries,
  rosters, game logs), nflverse `games.csv` (historical results + backtesting),
  public RSS news feeds, Kalshi public REST API (read-only).
- Prediction version history: every prediction saved with data, seed, market
  price, assumptions; injury-driven updates are recorded as new versions with
  reasons; losing predictions are never deleted.
- Source-health panel, notification importance ranking with cooldowns, original
  synthesized interface sounds, Exo 2 branding (SIL OFL 1.1).

## Building from source

GitHub Actions (`.github/workflows/build.yml`) on `windows-2022`:
restore → run engine tests (xUnit) → generate brand assets (`TuckerAI.Tools`:
icon, splash, sounds) → compile and self-contained publish with Visual Studio
MSBuild (win-x64) → Inno Setup installer → installer attached to the `v1.0.0`
release.

The app is built with Visual Studio's `MSBuild.exe`, not `dotnet build`: the
out-of-process XAML compiler that `dotnet build` starts exits with code 1 and
prints no diagnostics at all, while MSBuild runs the same compiler in process.

Locally (Windows 11 + .NET 8 SDK + Visual Studio 2022 Build Tools + Inno Setup 6):

```
dotnet test tests/TuckerAI.Tests/TuckerAI.Tests.csproj
dotnet run --project src/TuckerAI.Tools -- gen --out src/TuckerAI.App/Assets
msbuild src/TuckerAI.App/TuckerAI.App.csproj /t:Publish /p:Configuration=Release /p:Platform=x64 /p:RuntimeIdentifier=win-x64 /p:SelfContained=true /p:PublishDir=<repo>\publish\
"C:\Program Files (x86)\Inno Setup 6\ISCC.exe" installer/TuckerAI.iss
```

## Repository layout

| Path | Contents |
| --- | --- |
| `src/TuckerAI.Core` | Statistical engine, data clients, SQLite store, notifier, assistant brain |
| `src/TuckerAI.App` | WinUI 3 application (15 pages, Tucker character, chat, onboarding) |
| `src/TuckerAI.Tools` | Generates the original icon, splash and interface sounds at build time |
| `tests/TuckerAI.Tests` | xUnit tests with clearly-labeled provider-shaped fixtures |
| `installer/` | Inno Setup installer script (branded, shortcuts, uninstaller) |
| `docs/` | License, font license, model documentation, data sources, build report |

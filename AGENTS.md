# Agent notes

Working notes for anyone (human or agent) changing this repository. Read this before touching the code.

## Repository shape

| Path | Contents |
|---|---|
| `Jellyfin.Plugin.PhoenixAdult/` | The plugin: `Sites/` (one handler per network/site), `Providers/`, `Helpers/`, `Configuration/`, `ScheduledTasks/`, `Web/`, `ExternalIds/` |
| `Jellyfin.Plugin.PhoenixAdult.Tests/` | xUnit tests: offline data checks, cassette replays, online provider regression |
| `data/` | `SiteList.json` (networks, base URLs, search URLs), `IdRoutes.json` (code to sites), `Actors.json`, `Genres.json` |
| `docs/` | User and maintainer documentation |
| `scripts/` | `manifest.sh`, `provider-regression.sh`, `harvest-madou-labels.sh` |

## Upstream boundary

- This is a fork. Send changes as PRs to the fork's own default branch, never to the upstream project `DirtyRacer1337/Jellyfin.Plugin.PhoenixAdult`.
- Do not let Dependabot bump assemblies that Jellyfin's shared framework already provides (`Microsoft.Extensions.*`, `Microsoft.AspNetCore.*`, `Microsoft.NETCore.*`, `System.*`). The release repacks only the plugin into a single DLL, so a version the server does not ship fails to load at runtime. `.github/dependabot.yml` already ignores them.

## Target server version

- Follow the latest stable Jellyfin release. The plugin targets ABI 12 (`targetAbi 12.0.0.0`) and is loaded by current 12.x servers.
- Jellyfin 10.11 and later ship a React web client (`#reactRoot`, hash routes such as `#/details?id=...`). The old jQuery DOM class names (`.actionSheet`, `.btnMoreCommands`, `#itemDetailPage`) no longer exist, so do not write selectors against them.

## Building

```bash
dotnet build Jellyfin.Plugin.PhoenixAdult/PhoenixAdult.csproj -c Release        # Jellyfin (net10.0)
dotnet build Jellyfin.Plugin.PhoenixAdult/PhoenixAdult.csproj -c Release.Emby   # Emby (net8.0, __EMBY__)
```

Both release configurations run ILRepack and write `Jellyfin.Plugin.PhoenixAdult@v<version>.zip` / `Emby.Plugin.PhoenixAdult@v<version>.zip` to the repository root.

## Testing

```bash
# Offline (what CI runs): data integrity, cassette replay, catalog consistency
dotnet test Jellyfin.Plugin.PhoenixAdult.Tests/Jellyfin.Plugin.PhoenixAdult.Tests.csproj -c Release --filter "Category!=Online"

# Online provider regression (hits real sites, needs network)
dotnet test Jellyfin.Plugin.PhoenixAdult.Tests/Jellyfin.Plugin.PhoenixAdult.Tests.csproj -c Release \
  --filter "Category=Online&FullyQualifiedName~ProviderRegression"
```

- Offline runs must be green before a change is proposed. Run them at least twice: several cases are timing sensitive.
- Online cases are data-driven from `Jellyfin.Plugin.PhoenixAdult.Tests/ProviderRegression/ProviderCases.json`. Many sites are unreachable, retired or geo-blocked, so an online failure is not automatically a code bug: compare the same case against the commit before your change before you "fix" it.
- Cassettes (`ProviderRegression/Cassettes/*.json`) are recorded HTTP exchanges plus result snapshots. Replay compares every field, so a changed output fails with a diff. Re-record with:

```bash
PHOENIX_RECORD_CASSETTES=1 dotnet test ... --filter "FullyQualifiedName~CassetteRecordingTests"
```

A cassette whose case no longer exists in the catalog fails on purpose: delete or rename it together with the case.

## Code conventions

- Sites implement `IProviderBase` and stay `internal`. Reach site data through `SiteKey` / `SiteInfo` and `Helper.GetSearch*`, not raw `int[]` indexing.
- Fetch pages through `Fetcher.Html`. It tries the direct request first and falls back to FlareSolverr on a Cloudflare challenge or an edge error. Use `HTTP.Request` directly only when you need the raw response.
- Parse dates with `DateParser` (always invariant culture), build result objects with `SceneResult`.
- Platform differences live in `PlatformAdapter` and the global `PersonKind` alias. Do not add `#if __EMBY__` to `Sites/`.
- Error handling: let cancellation propagate. Wrap calls with `CallGuard`, or add `when (!cancellationToken.IsCancellationRequested)`; a bare `catch (Exception)` is not accepted.
- Keep static state thread-safe. `RegexCache`, `ProviderFactory` and `Database` are shared process-wide; clear their caches after changing the underlying data (`Database.Invalidate()`).
- Format before committing: `dotnet format Jellyfin.Plugin.PhoenixAdult/PhoenixAdult.csproj --verify-no-changes` must pass (CI enforces it).

## Data files

- `data/*.json` is downloaded by the "Update Database" task, so local edits can be overwritten. Change it upstream or keep a `*.local.json` override (`IdRoutes.local.json`, `Actors.local.json` are merged at load).
- `SiteList.json` keys are site ids: `SiteIDList` maps a group id to the handler class name, `Sites` maps group to site to `[name, baseUrl, searchUrl]`. A handler name resolves case-insensitively.
- After editing data, run the offline tests: `SiteListDataTests`, `IdRoutesDataTests` and `ProviderRegressionCatalogTests` check the mapping between data and code.

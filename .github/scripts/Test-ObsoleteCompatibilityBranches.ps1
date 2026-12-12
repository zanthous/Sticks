[CmdletBinding()]
param(
    # Official osu! tags of the current releases. When omitted, they are read from the file that
    # Resolve-OsuCompatibility.ps1 writes to RUNNER_TEMP earlier in the same job.
    [string] $LazerTag,
    [string] $TachyonTag,
    [string[]] $ProjectPath = @(".\osu.Game.Rulesets.Sticks", ".\osu.Game.Rulesets.Sticks.Tests")
)

$ErrorActionPreference = "Stop"

# Each boundary is an upstream API change that the two channels may disagree on. Sticks compiles the
# matching branch when Symbol is defined. A boundary is obsolete once both channels are on the same
# side of it, and its conditional code must then be removed.
$boundaries = @(
    @{
        # osu! 2026.1204.0 Tachyon: PerformanceCalculator.CreatePerformanceAttributes(IScoreInfo, Mod[], DifficultyAttributes).
        # The ruleset API version did not change, so the boundary is identified from the source itself.
        Symbol = "STICKS_RULESET_API_2026_1204"
        UpstreamPath = "osu.Game/Rulesets/Difficulty/PerformanceCalculator.cs"
        Marker = "CreatePerformanceAttributes(IScoreInfo score, Mod[] mods"
    }
    @{
        # osu! 2026.1211.0 Tachyon (first released as 2026.1211.1): BeatmapUpdater takes a LocalCachedBeatmapMetadataSource instead of a Storage.
        # Only the tests construct a BeatmapUpdater. The ruleset API version did not change.
        Symbol = "STICKS_RULESET_API_2026_1211"
        UpstreamPath = "osu.Game/Beatmaps/BeatmapUpdater.cs"
        Marker = "LocalCachedBeatmapMetadataSource localMetadataCache"
    }
)

if ([string]::IsNullOrWhiteSpace($LazerTag) -or [string]::IsNullOrWhiteSpace($TachyonTag)) {
    $stateFile = if ($env:RUNNER_TEMP) { Join-Path $env:RUNNER_TEMP "osu-compatibility-releases.json" } else { $null }

    if ($null -eq $stateFile -or -not (Test-Path -LiteralPath $stateFile -PathType Leaf)) {
        throw "Official osu! tags are unknown. Pass -LazerTag and -TachyonTag, or run Resolve-OsuCompatibility.ps1 first in the same job."
    }

    $state = Get-Content -Raw -LiteralPath $stateFile | ConvertFrom-Json
    $LazerTag = $state.lazer_tag
    $TachyonTag = $state.tachyon_tag
}

function Test-UpstreamMarker([string] $tag, [string] $path, [string] $marker) {
    $uri = "https://raw.githubusercontent.com/ppy/osu/$([Uri]::EscapeDataString($tag))/$path"
    $source = (Invoke-WebRequest -UseBasicParsing -Uri $uri).Content
    return $source.Contains($marker)
}

$sourceFiles = Get-ChildItem -LiteralPath $ProjectPath -Recurse -File |
    Where-Object { $_.FullName -notmatch '[\\/](bin|obj)[\\/]' } |
    Where-Object { $_.Extension -in ".cs", ".csproj", ".props", ".targets" }

$knownSymbols = @($boundaries | ForEach-Object { $_.Symbol })
$unknown = @($sourceFiles | Select-String -Pattern "STICKS_RULESET_API_\w+" -AllMatches |
    Where-Object { $_.Matches | Where-Object { $knownSymbols -notcontains $_.Value } })

if ($unknown.Count -gt 0) {
    $locations = $unknown | ForEach-Object { "$($_.Path):$($_.LineNumber)" }
    throw "Unexpected compatibility symbol. Remove obsolete branches and build properties, or add an API boundary guard if a new upstream API requires them. Found at: $($locations -join ', ')"
}

foreach ($boundary in $boundaries) {
    $matches = @($sourceFiles | Select-String -SimpleMatch $boundary.Symbol)

    if ($matches.Count -eq 0) {
        continue
    }

    $lazerHasApi = Test-UpstreamMarker $LazerTag $boundary.UpstreamPath $boundary.Marker
    $tachyonHasApi = Test-UpstreamMarker $TachyonTag $boundary.UpstreamPath $boundary.Marker

    if ($lazerHasApi -eq $tachyonHasApi) {
        $locations = $matches | ForEach-Object { "$($_.Path):$($_.LineNumber)" }
        $side = if ($lazerHasApi) { "both have" } else { "neither has" }
        throw "Compatibility conditional $($boundary.Symbol) is obsolete: $side the new API ($LazerTag, $TachyonTag). Remove the unused branches, the build property and this boundary. Found at: $($locations -join ', ')"
    }

    Write-Host "$($boundary.Symbol) is still needed: $LazerTag new API = $lazerHasApi, $TachyonTag new API = $tachyonHasApi."
}

# Extrait de CHANGELOG.md la section d'une version donnée (ex. : -Version 0.1.0).
# Échoue si la section est absente, pour ne jamais publier une version sans note.
param(
    [Parameter(Mandatory = $true)][string]$Version,
    [string]$ChangelogPath = "CHANGELOG.md"
)

$lines = Get-Content -Path $ChangelogPath -Encoding UTF8
$header = "## [V$Version]"
$start = -1
for ($i = 0; $i -lt $lines.Count; $i++) {
    if ($lines[$i].StartsWith($header)) { $start = $i; break }
}
if ($start -lt 0) {
    Write-Error "Aucune section '$header' dans $ChangelogPath. Ajoutez la note de version avant de publier."
    exit 1
}

$body = @()
for ($j = $start + 1; $j -lt $lines.Count; $j++) {
    if ($lines[$j].StartsWith("## [")) { break }
    $body += $lines[$j]
}
($body -join "`n").Trim()

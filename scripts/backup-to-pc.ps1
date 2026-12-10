# Copies a fresh backup of the live database from the Oracle server to this PC.
# Usage:  pwsh scripts/backup-to-pc.ps1 [-Destination <folder>] [-Keep <count>]
# Needs the deploy key (~/.ssh/kingshot_oracle) and the server address: the KINGSHOT_HOST environment variable, or
# typed when asked (DEPLOY_HOST is a repository secret, which cannot be read back). To set it once for your user:
#   [Environment]::SetEnvironmentVariable('KINGSHOT_HOST', '<server IP>', 'User')
# Keeps the newest -Keep files in the destination folder.
param(
    [string]$Destination = (Join-Path $HOME 'Documents\Kingshot-Backups'),
    [int]$Keep = 30
)
$ErrorActionPreference = 'Stop'

$key = Join-Path $HOME '.ssh\kingshot_oracle'
if (-not (Test-Path $key)) { throw "Deploy key not found: $key" }
$server = $env:KINGSHOT_HOST
if (-not $server) { $server = (Read-Host 'Server address (the DEPLOY_HOST secret)').Trim() }
if (-not $server) { throw 'Set KINGSHOT_HOST or type the server address.' }

New-Item -ItemType Directory -Force -Path $Destination | Out-Null
$name = 'kingshot-{0}.sql.gz' -f (Get-Date).ToUniversalTime().ToString('yyyyMMdd-HHmm')
$remote = "/tmp/$name"

# Dump inside the MySQL container to a file on the server, copy it here, then delete the server copy.
$dump = "set -o pipefail; umask 077; sudo docker exec kingshot-db-1 sh -c 'exec mysqldump --single-transaction --routines --no-tablespaces -uroot -p""`$MYSQL_ROOT_PASSWORD"" kingshot 2>/dev/null' | gzip > $remote && test -s $remote || { rm -f $remote; exit 1; }"
ssh -i $key "ubuntu@$server" $dump
if ($LASTEXITCODE -ne 0) { throw 'The dump on the server failed.' }
scp -q -i $key "ubuntu@${server}:$remote" (Join-Path $Destination $name)
$copied = $LASTEXITCODE
ssh -i $key "ubuntu@$server" "rm -f $remote"
if ($copied -ne 0) { throw 'Copying the dump to this PC failed.' }

Get-ChildItem $Destination -Filter 'kingshot-*.sql.gz' | Sort-Object Name -Descending | Select-Object -Skip $Keep | Remove-Item
$file = Get-Item (Join-Path $Destination $name)
'Saved {0} ({1:N0} KB)' -f $file.FullName, ($file.Length / 1KB)

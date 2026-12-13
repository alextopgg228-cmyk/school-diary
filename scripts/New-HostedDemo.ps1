param(
    [string]$Destination = (Join-Path $PWD 'hosted-demo')
)

$ErrorActionPreference = 'Stop'
$directory = Join-Path (Split-Path -Parent $PSScriptRoot) 'database'
$schema = Get-Content -LiteralPath (Join-Path $directory '01-schema.sql') -Raw -Encoding UTF8
$data = Get-Content -LiteralPath (Join-Path $directory '02-demo.sql') -Raw -Encoding UTF8
$schemaStart = $schema.IndexOf('SET XACT_ABORT ON;',[StringComparison]::Ordinal)
if ($schemaStart -lt 0) { throw 'Schema start not found.' }
$schema = $schema.Substring($schemaStart)
$logins = @('admin','teacher','teacher2','teacher3','student','student2','student3','student4','student5','student6','parent','parent2')
$hashes = New-Object 'System.Collections.Generic.List[string]'
$accounts = New-Object 'System.Collections.Generic.List[string]'
$rng = [Security.Cryptography.RandomNumberGenerator]::Create()
try {
    foreach ($login in $logins) {
        $salt = New-Object byte[] 16
        $secret = New-Object byte[] 18
        $rng.GetBytes($salt)
        $rng.GetBytes($secret)
        $password = [Convert]::ToBase64String($secret).Replace('+','-').Replace('/','_')
        $kdf = [Security.Cryptography.Rfc2898DeriveBytes]::new(
            $password, $salt, 600000, [Security.Cryptography.HashAlgorithmName]::SHA256
        )
        try {
            $hash = [Convert]::ToBase64String($salt) + '.' + [Convert]::ToBase64String($kdf.GetBytes(32))
        } finally { $kdf.Dispose() }
        $hashes.Add("DECLARE @$login nvarchar(256)=N'$hash';")
        $accounts.Add(("{0,-10} {1}" -f $login,$password))
    }
} finally { $rng.Dispose() }

$flags = @'
SET ANSI_NULLS ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET ARITHABORT ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET QUOTED_IDENTIFIER ON;
SET NUMERIC_ROUNDABORT OFF;
SET NOCOUNT ON;
GO
'@
$startSeed = @'
SET XACT_ABORT ON;
BEGIN TRY
BEGIN TRANSACTION;
DECLARE @lockResult int;
EXEC @lockResult = sys.sp_getapplock @Resource='SchoolDiary.Write', @LockMode='Exclusive', @LockTimeout=10000;
IF @lockResult < 0 THROW 50002, 'Could not lock the database.', 1;
'@
$endSeed = @'
COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
GO
'@

$scriptFile = Join-Path $Destination 'SchoolDiaryDB-hosted.sql'
$accountsFile = Join-Path $Destination 'ACCOUNTS.txt'
if ((Test-Path -LiteralPath $scriptFile) -or (Test-Path -LiteralPath $accountsFile)) {
    throw 'The target already contains an SQL script or accounts. Choose another destination.'
}
New-Item -ItemType Directory -Path $Destination -Force | Out-Null
$utf8 = [System.Text.UTF8Encoding]::new($true)
$newLine = [Environment]::NewLine
$sql = @('-- Run in the empty MSSQL database already created at the hosting provider.', $flags, $schema.Trim(), $startSeed,
        ($hashes -join $newLine), $data.Trim(), $endSeed) -join ($newLine + $newLine)
[System.IO.File]::WriteAllText($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($scriptFile),$sql,$utf8)
[System.IO.File]::WriteAllLines($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($accountsFile),[string[]]$accounts,$utf8)
Write-Output "SQL and account files created in $Destination"

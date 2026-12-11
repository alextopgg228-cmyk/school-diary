$env:LocalHttp = 'true'
$env:ASPNETCORE_URLS = 'http://localhost:5090'
if (-not $env:ConnectionStrings__SchoolDiary) {
    $env:ConnectionStrings__SchoolDiary = 'Server=.\SQLEXPRESS;Database=SchoolDiaryDB;Integrated Security=True;Encrypt=True;TrustServerCertificate=True'
}
dotnet run --project (Join-Path $PSScriptRoot 'SchoolDiary.Api.csproj')

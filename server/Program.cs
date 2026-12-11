using System.Text.Json;
using System.Threading.RateLimiting;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.FileProviders;

var maintenanceFlags = new[] { "--init", "--seed", "--create-admin" };
var builder = WebApplication.CreateBuilder(args.Where(a => !maintenanceFlags.Contains(a)).ToArray());
var connection = builder.Configuration.GetConnectionString("SchoolDiary")!;
var db = new Db(connection);
if (args.Contains("--init") || args.Contains("--seed") || args.Contains("--create-admin"))
{
    string PathFor(string name) => Path.Combine(AppContext.BaseDirectory, "database", name);
    if (args.Contains("--init"))
    {
        await db.Init(PathFor("01-schema.sql"));
        Console.WriteLine("Схема SchoolDiaryDB подготовлена.");
    }
    if (args.Contains("--seed"))
    {
        string[] names = ["admin","teacher","teacher2","teacher3","student","student2","student3","student4",
            "student5","student6","parent","parent2"];
        var credentials = names.ToDictionary(x => x, _ => Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(9)));
        var values = credentials.Select(x => (x.Key, (object?)Passwords.Hash(x.Value))).ToArray();
        var seed = await File.ReadAllTextAsync(PathFor("02-demo.sql"));
        await db.Write(sql => sql.Exec(seed, values));
        Console.WriteLine("Логины и временные пароли учебного стенда");
        foreach (var (login, password) in credentials) Console.WriteLine($"{login,-10} {password}");
    }
    if (args.Contains("--create-admin"))
    {
        var password = Environment.GetEnvironmentVariable("DIARY_ADMIN_PASSWORD");
        if (password is null || password.Length is < 12 or > 128)
            throw new InvalidOperationException("Задайте DIARY_ADMIN_PASSWORD длиной от 12 до 128 символов.");
        await db.Write(sql => sql.Exec("""
            IF EXISTS(SELECT 1 FROM Users WHERE Login=N'admin') THROW 50003,N'Логин admin уже занят.',1;
            INSERT Users(RoleId,Login,PasswordHash,LastName,FirstName)
            SELECT Id,N'admin',@hash,N'Администратор',N'Дневник' FROM Roles WHERE Code='Admin';
            """, ("hash", Passwords.Hash(password))));
        Console.WriteLine("Администратор создан, логин admin.");
    }
    return;
}

builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.DictionaryKeyPolicy = JsonNamingPolicy.CamelCase);
builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = true);
var origin = builder.Configuration["ClientOrigin"];
if (!string.IsNullOrWhiteSpace(origin))
    builder.Services.AddCors(options => options.AddDefaultPolicy(policy =>
        policy.WithOrigins(origin).WithHeaders("Authorization", "Content-Type").WithMethods("GET", "POST", "PUT", "DELETE")));
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = 429;
    options.OnRejected = (context, token) => new ValueTask(context.HttpContext.Response.WriteAsJsonAsync(
        new { error = "Слишком много попыток входа. Повторите через минуту." }, token));
    options.AddPolicy("login", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "local", _ => new FixedWindowRateLimiterOptions
        { PermitLimit = 12, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
});
var app = builder.Build();
var localHttp = builder.Configuration.GetValue<bool>("LocalHttp");
app.Use(async (http, next) =>
{
    if (http.Request.Path.StartsWithSegments("/api"))
        http.Response.Headers.CacheControl = "no-store";
    http.Response.Headers.XContentTypeOptions = "nosniff";
    try { await next(); }
    catch (RequestError ex) { await Error(http, ex.Status, ex.Message); }
    catch (BadHttpRequestException) { await Error(http, 400, "Проверьте параметры запроса."); }
    catch (SqlException ex) when (ex.Number is 2601 or 2627 or 547 or 50002)
    {
        await Error(http, 400, ex.Number == 50002
            ? "База занята. Повторите операцию."
            : "Запись уже существует, связана с другими данными или содержит недопустимое значение.");
    }
    catch (Exception ex) when (!http.Response.HasStarted)
    {
        app.Logger.LogError(ex, "Ошибка при выполнении {Method} {Path}", http.Request.Method, http.Request.Path);
        await Error(http, 500, "Сервер не смог обработать запрос. Проверьте подключение и повторите.");
    }
});
if (!localHttp) app.UseHttpsRedirection();
if (!string.IsNullOrWhiteSpace(origin)) app.UseCors();
app.UseRateLimiter();
var web = new PhysicalFileProvider(Path.Combine(AppContext.BaseDirectory, "wwwroot"));
app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = web });
app.UseStaticFiles(new StaticFileOptions { FileProvider = web });
app.MapGet("/api/config", () => new { connected = true });
app.MapGet("/api/health", () => db.Read(async sql => await sql.One("SELECT 1 AS Ready")));
Api.Map(app, db);
app.Run();

static async Task Error(HttpContext http, int status, string message)
{
    http.Response.StatusCode = status;
    await http.Response.WriteAsJsonAsync(new { error = message });
}

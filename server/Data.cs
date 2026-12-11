using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

using Row = System.Collections.Generic.Dictionary<string, object?>;

sealed class Db(string connectionString)
{
    public async Task<T> Read<T>(Func<Sql, Task<T>> action)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        return await action(new Sql(connection));
    }

    public async Task<T> Write<T>(Func<Sql, Task<T>> action)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        var sql = new Sql(connection, transaction);
        await sql.Exec("""
            DECLARE @result int;
            EXEC @result=sp_getapplock @Resource='SchoolDiary.Write', @LockMode='Exclusive', @LockTimeout=10000;
            IF @result<0 THROW 50002,N'Запись занята. Повторите операцию.',1;
            """);
        var result = await action(sql);
        await transaction.CommitAsync();
        return result;
    }

    public async Task Init(string path)
    {
        var master = new SqlConnectionStringBuilder(connectionString) { InitialCatalog = "master" };
        await new Db(master.ConnectionString).Read(async sql =>
        {
            foreach (var batch in Regex.Split(await File.ReadAllTextAsync(path), @"(?im)^\s*GO\s*$"))
                if (!string.IsNullOrWhiteSpace(batch))
                    await sql.Exec(batch);
            return true;
        });
    }
}

sealed class Sql(SqlConnection connection, SqlTransaction? transaction = null)
{
    SqlCommand Command(string statement, (string Name, object? Value)[] parameters)
    {
        var command = new SqlCommand(statement, connection, transaction);
        foreach (var (name, value) in parameters)
        {
            if (value is null)
                command.Parameters.AddWithValue(name, DBNull.Value);
            else if (value is TimeSpan time)
                command.Parameters.Add(name, SqlDbType.Time).Value = time;
            else
                command.Parameters.AddWithValue(name, value);
        }
        return command;
    }

    public async Task<List<Row>> Rows(string statement, params (string, object?)[] parameters)
    {
        await using var command = Command(statement, parameters);
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<Row>();
        while (await reader.ReadAsync())
        {
            var row = new Row(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < reader.FieldCount; i++)
                row.Add(reader.GetName(i), reader.IsDBNull(i) ? null : reader.GetValue(i));
            rows.Add(row);
        }
        return rows;
    }

    public async Task<Row?> One(string statement, params (string, object?)[] parameters) =>
        (await Rows(statement, parameters)).SingleOrDefault();

    public async Task<int> Exec(string statement, params (string, object?)[] parameters)
    {
        await using var command = Command(statement, parameters);
        return await command.ExecuteNonQueryAsync();
    }

    public async Task Audit(int user, string action, string entity, int id, string? details = null) =>
        await Exec("INSERT AuditLog(UserId,Action,EntityName,EntityId,Details) VALUES(@user,@action,@entity,@id,@details)",
            ("user", user), ("action", action), ("entity", entity), ("id", id), ("details", details));
}

sealed record Actor(int Id, string Role, string Name);
sealed class RequestError(int status, string message) : Exception(message)
{
    public int Status { get; } = status;
}

static class Passwords
{
    const int Iterations = 600_000;
    public static string Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        return Convert.ToBase64String(salt) + "." + Convert.ToBase64String(Derive(password, salt));
    }

    public static bool Verify(string password, string? hash)
    {
        var fields = hash?.Split('.');
        var salt = fields?.Length == 2 ? Convert.FromBase64String(fields[0]) : new byte[16];
        var actual = Derive(password, salt);
        return fields?.Length == 2 && CryptographicOperations.FixedTimeEquals(actual, Convert.FromBase64String(fields[1]));
    }

    static byte[] Derive(string password, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, 32);

    public static byte[] Digest(string token) => SHA256.HashData(Encoding.ASCII.GetBytes(token));
}

using System.Globalization;
using System.Security.Cryptography;

using Row = System.Collections.Generic.Dictionary<string, object?>;

static partial class Api
{
    const string FullName = "CONCAT(u.LastName,N' ',u.FirstName,COALESCE(N' '+u.MiddleName,N''))";
    const string StudentInfo = $"""
        SELECT st.Id,{FullName} Name,c.Id ClassId,c.Name ClassName,y.Id AcademicYearId,y.Name AcademicYear
        FROM Students st JOIN Users u ON u.Id=st.UserId JOIN Classes c ON c.Id=st.ClassId
        JOIN AcademicYears y ON y.Id=c.AcademicYearId
        """;
    const string ScheduleInfo = $"""
        SELECT s.Id,s.ClassId,c.Name ClassName,s.SubjectId,p.Name Subject,s.TeacherId,{FullName} Teacher,
         s.AcademicYearId,s.DayOfWeek,s.LessonNumber,CONVERT(varchar(5),s.StartTime,108) StartTime,
         CONVERT(varchar(5),s.EndTime,108) EndTime,s.Room
        FROM Schedule s JOIN Classes c ON c.Id=s.ClassId JOIN Subjects p ON p.Id=s.SubjectId
        JOIN Teachers t ON t.Id=s.TeacherId JOIN Users u ON u.Id=t.UserId
        """;

    public static void Map(WebApplication app, Db db)
    {
        var auth = app.MapGroup("/api/auth");
        auth.MapPost("/login", (LoginRequest request) => Login(db, request)).RequireRateLimiting("login");
        auth.MapPost("/logout", async (HttpContext http) =>
        {
            var token = Token(http);
            await db.Read(sql => sql.Exec("DELETE Sessions WHERE TokenHash=@token", ("token", token)));
            return Results.Ok(new { ok = true });
        });
        auth.MapGet("/me", (HttpContext http, CancellationToken _) => db.Read(sql => Current(sql, http)));

        var students = app.MapGroup("/api/students");
        students.MapGet("/my", (HttpContext http, CancellationToken _) => Read(db, http, "Student Parent", async (sql, actor) =>
            await sql.Rows(StudentInfo + """
                 WHERE u.IsActive=1 AND ((@role='Student' AND st.UserId=@user) OR (@role='Parent' AND EXISTS
                 (SELECT 1 FROM ParentStudent ps WHERE ps.ParentId=@user AND ps.StudentId=st.Id)))
                 ORDER BY u.LastName,u.FirstName,st.Id
                """, ("user", actor.Id), ("role", actor.Role))));
        students.MapGet("/{id:int}/schedule", (int id, string? from, string? to, HttpContext http) =>
            StudentRead(db, http, id, async (sql, _) =>
            {
                var (start, end) = Dates(from, to, 31);
                return await sql.Rows("""
                    SELECT LessonDateId,[Date],Topic,LessonNumber,CONVERT(varchar(5),StartTime,108) StartTime,
                     CONVERT(varchar(5),EndTime,108) EndTime,Room,Subject,SubjectId,Teacher
                    FROM vStudentSchedule WHERE StudentId=@id AND IsCancelled=0 AND [Date] BETWEEN @from AND @to
                    ORDER BY [Date],LessonNumber
                    """, ("id", id), ("from", start), ("to", end));
            }));
        students.MapGet("/{id:int}/grades/current", (int id, int? subjectId, int? termId, string? from, string? to, HttpContext http) =>
            StudentRead(db, http, id, async (sql, student) =>
            {
                var year = Number(student, "AcademicYearId");
                if (termId.HasValue)
                    Require(await sql.One("SELECT Id FROM Terms WHERE Id=@id AND AcademicYearId=@year", ("id", termId), ("year", year)) is not null,
                        "Четверть не относится к учебному году ученика.");
                var (start, end) = Dates(from, to, 370);
                return await sql.Rows("""
                    SELECT g.Id,g.SubjectId,g.Subject,g.[Date],g.Value,g.Comment,g.Teacher,
                     AVG(CAST(g.Value AS decimal(7,4))) OVER(PARTITION BY g.SubjectId) Average
                    FROM vCurrentGrades g
                    WHERE g.StudentId=@student AND (@subject IS NULL OR g.SubjectId=@subject) AND g.[Date] BETWEEN @from AND @to
                     AND (@term IS NULL OR EXISTS(SELECT 1 FROM Terms t WHERE t.Id=@term AND g.[Date] BETWEEN t.StartDate AND t.EndDate))
                    ORDER BY g.[Date] DESC,g.LessonNumber,g.Id
                    """, ("student", id), ("subject", subjectId), ("term", termId), ("from", start), ("to", end));
            }));
        students.MapGet("/{id:int}/grades/final", (int id, HttpContext http) =>
            StudentRead(db, http, id, async (sql, student) =>
            {
                int year = Number(student, "AcademicYearId");
                int classId = Number(student, "ClassId");
                var terms = await Terms(sql, year);
                var subjects = await sql.Rows("""
                    SELECT s.Id,s.Name,AVG(CAST(g.Value AS decimal(7,4))) Average
                    FROM TeacherAssignments a JOIN Subjects s ON s.Id=a.SubjectId
                    LEFT JOIN vCurrentGrades g ON g.SubjectId=s.Id AND g.StudentId=@id
                    WHERE a.ClassId=@class AND a.AcademicYearId=@year GROUP BY s.Id,s.Name ORDER BY s.Name
                    """, ("id", id), ("class", classId), ("year", year));
                var results = await sql.Rows("""
                    SELECT SubjectId,TermId,IsAnnual,AverageValue,FinalValue,IsOverride,Comment
                    FROM vFinalGrades WHERE StudentId=@id AND AcademicYearId=@year
                    """, ("id", id), ("year", year));
                return new { terms, subjects, results };
            }));

        var teacher = app.MapGroup("/api/teacher");
        teacher.MapGet("/classes", (HttpContext http, CancellationToken _) => Staff(db, http, (sql, actor) => sql.Rows("""
            SELECT DISTINCT ClassId Id,ClassName Name,AcademicYearId FROM vTeacherClasses
            WHERE @admin=1 OR UserId=@user ORDER BY Name
            """, ("admin", actor.Role == "Admin"), ("user", actor.Id))));
        teacher.MapGet("/subjects", (int classId, HttpContext http) => Staff(db, http, (sql, actor) => sql.Rows("""
            SELECT SubjectId Id,Subject Name,TeacherId,AcademicYearId FROM vTeacherClasses
            WHERE ClassId=@class AND (@admin=1 OR UserId=@user) ORDER BY Name
            """, ("class", classId), ("admin", actor.Role == "Admin"), ("user", actor.Id))));
        teacher.MapGet("/terms", (int classId, HttpContext http) => Staff(db, http, async (sql, actor) =>
        {
            var row = await sql.One("""
                SELECT DISTINCT AcademicYearId FROM vTeacherClasses WHERE ClassId=@class AND (@admin=1 OR UserId=@user)
                """, ("class", classId), ("admin", actor.Role == "Admin"), ("user", actor.Id));
            if (row is null) throw new RequestError(403, "Этот класс вам недоступен.");
            return await Terms(sql, Number(row, "AcademicYearId"));
        }));
        teacher.MapGet("/schedule", (int? classId, int? subjectId, int? teacherId, int? dayOfWeek, HttpContext http) =>
            Staff(db, http, (sql, actor) => BrowseSchedule(sql, actor, classId, subjectId, teacherId, dayOfWeek)));
        teacher.MapPost("/schedule", (ScheduleBody body, HttpContext http) =>
            Staff(db, http, (sql, actor) => SaveSchedule(sql, actor, null, body), true));
        teacher.MapPut("/schedule/{id:int}", (int id, ScheduleBody body, HttpContext http) =>
            Staff(db, http, (sql, actor) => SaveSchedule(sql, actor, id, body), true));
        teacher.MapDelete("/schedule/{id:int}", (int id, HttpContext http) =>
            Staff(db, http, (sql, actor) => DeleteSchedule(sql, actor, id), true));
        teacher.MapGet("/gradebook", (int classId, int subjectId, int? termId, string? from, string? to, HttpContext http) =>
            Staff(db, http, (sql, actor) => Gradebook(sql, actor, classId, subjectId, termId, from, to)));
        teacher.MapPost("/grades", (GradeBody body, HttpContext http) =>
            Staff(db, http, (sql, actor) => SaveGrade(sql, actor, null, body), true));
        teacher.MapPut("/grades/{id:int}", (int id, GradeBody body, HttpContext http) =>
            Staff(db, http, (sql, actor) => SaveGrade(sql, actor, id, body), true));
        teacher.MapDelete("/grades/{id:int}", (int id, HttpContext http) =>
            Staff(db, http, (sql, actor) => DeleteGrade(sql, actor, id), true));
        teacher.MapGet("/final-grades", (int classId, int subjectId, int? termId, HttpContext http) =>
            Staff(db, http, (sql, actor) => FinalRows(sql, actor, classId, subjectId, termId)));
        teacher.MapPut("/final-grades", (FinalBody body, HttpContext http) =>
            Staff(db, http, (sql, actor) => SaveFinal(sql, actor, body), true));
        MapAdmin(app.MapGroup("/api/admin"), db);
    }

    static async Task<object> Login(Db db, LoginRequest request)
    {
        var login = (request.Login ?? "").Trim().ToLowerInvariant();
        var password = request.Password ?? "";
        Require(login.Length is > 0 and <= 64 && password.Length is > 0 and <= 128, "Введите логин и пароль.");
        var row = await db.Read(sql => sql.One($"""
            SELECT u.Id,u.PasswordHash,u.IsActive,r.Code Role,{FullName} Name
            FROM Users u JOIN Roles r ON r.Id=u.RoleId WHERE u.Login=@login
            """, ("login", login)));
        if (!Passwords.Verify(password, row?["PasswordHash"] as string) || row is null || !(bool)row["IsActive"]!)
            throw new RequestError(401, "Неверный логин или пароль.");
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var actor = new Actor(Number(row, "Id"), (string)row["Role"]!, (string)row["Name"]!);
        await db.Write(async sql =>
        {
            var unchanged = await sql.One("SELECT Id FROM Users WHERE Id=@id AND IsActive=1 AND PasswordHash=@hash",
                ("id", actor.Id), ("hash", row["PasswordHash"]));
            if (unchanged is null) throw new RequestError(401, "Учётная запись изменилась. Войдите заново.");
            await sql.Exec("DELETE Sessions WHERE ExpiresAt<=SYSUTCDATETIME()");
            await sql.Exec("INSERT Sessions(TokenHash,UserId,ExpiresAt) VALUES(@token,@user,DATEADD(hour,8,SYSUTCDATETIME()))",
                ("token", Passwords.Digest(token)), ("user", actor.Id));
            await sql.Audit(actor.Id, "Login", "Users", actor.Id);
            return true;
        });
        return new { token, actor.Id, actor.Role, actor.Name };
    }

    static byte[] Token(HttpContext http)
    {
        var header = http.Request.Headers.Authorization.ToString();
        if (header.Length != 71 || !header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) || !header.AsSpan(7).ToString().All(Uri.IsHexDigit))
            throw new RequestError(401, "Войдите в дневник.");
        return Passwords.Digest(header[7..]);
    }

    static async Task<Actor> Current(Sql sql, HttpContext http)
    {
        var row = await sql.One($"""
            SELECT u.Id,r.Code Role,{FullName} Name FROM Sessions s
            JOIN Users u ON u.Id=s.UserId JOIN Roles r ON r.Id=u.RoleId
            WHERE s.TokenHash=@token AND s.ExpiresAt>SYSUTCDATETIME() AND u.IsActive=1
            """, ("token", Token(http)));
        if (row is null) throw new RequestError(401, "Сеанс завершён. Войдите снова.");
        return new Actor(Number(row, "Id"), (string)row["Role"]!, (string)row["Name"]!);
    }

    static Task<T> Read<T>(Db db, HttpContext http, string roles, Func<Sql, Actor, Task<T>> run, bool write = false)
    {
        async Task<T> Execute(Sql sql)
        {
            var actor = await Current(sql, http);
            if (!roles.Split(' ').Contains(actor.Role)) throw new RequestError(403, "У этой роли нет доступа к разделу.");
            return await run(sql, actor);
        }
        return write ? db.Write(Execute) : db.Read(Execute);
    }

    static Task<T> Staff<T>(Db db, HttpContext http, Func<Sql, Actor, Task<T>> run, bool write = false) =>
        Read(db, http, "Teacher Admin", run, write);

    static Task<T> StudentRead<T>(Db db, HttpContext http, int id, Func<Sql, Row, Task<T>> run) =>
        Read(db, http, "Student Parent", async (sql, actor) =>
        {
            var student = await sql.One(StudentInfo + """
                 WHERE st.Id=@id AND u.IsActive=1 AND ((@role='Student' AND st.UserId=@user) OR
                 (@role='Parent' AND EXISTS(SELECT 1 FROM ParentStudent WHERE ParentId=@user AND StudentId=st.Id)))
                """, ("id", id), ("user", actor.Id), ("role", actor.Role));
            if (student is null) throw new RequestError(403, "Данные этого ученика вам недоступны.");
            return await run(sql, student);
        });

    static Task<List<Row>> Terms(Sql sql, int year) => sql.Rows("""
        SELECT Id,Name,StartDate,EndDate,SortOrder FROM Terms WHERE AcademicYearId=@year ORDER BY SortOrder
        """, ("year", year));

    static int Number(Row row, string name) => Convert.ToInt32(row[name]);
    static void Require(bool condition, string message)
    {
        if (!condition) throw new RequestError(400, message);
    }

    static string? Field(string? input, int length, string caption, bool required = false)
    {
        var value = input?.Trim();
        Require(!required || !string.IsNullOrEmpty(value), $"Заполните поле «{caption}».");
        Require(value is null || value.Length <= length, $"Поле «{caption}» должно содержать до {length} символов.");
        return string.IsNullOrEmpty(value) ? null : value;
    }

    static DateTime Date(string? text)
    {
        Require(DateTime.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            && date.Year is >= 1900 and <= 2199, "Введите дату в формате ГГГГ-ММ-ДД.");
        return date;
    }

    static (DateTime From, DateTime To) Dates(string? from, string? to, int days)
    {
        var start = from is null ? DateTime.Today.AddDays(1-days) : Date(from);
        var end = to is null ? DateTime.Today : Date(to);
        Require(start <= end && (end-start).TotalDays < days, $"Укажите диапазон длиной до {days} дней.");
        return (start, end);
    }
}

sealed record LoginRequest(string? Login, string? Password);
sealed record ScheduleBody(int ClassId, int SubjectId, int TeacherId, int DayOfWeek, int LessonNumber, string? StartTime, string? EndTime, string? Room);
sealed record GradeBody(int StudentId, int LessonDateId, int Value, string? Comment);
sealed record FinalBody(int ClassId, int SubjectId, int StudentId, int? TermId, int? Value, string? Comment);

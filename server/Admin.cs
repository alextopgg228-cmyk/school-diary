using System.Text.Json;
using System.Text.RegularExpressions;
using Row = System.Collections.Generic.Dictionary<string, object?>;

static partial class Api
{
    sealed record Input(string Key, string Label, string Kind, int Max = 0, bool Required = true, string? Options = null);
    sealed record Directory(string Key, string Name, string Table, string Select, Input[] Fields);

    static readonly Directory[] Directories =
    [
        new("users","Пользователи","Users","""
            SELECT u.Id,u.Login,r.Name RoleName,r.Code Role,u.LastName,u.FirstName,u.MiddleName,u.Email,u.Phone,
             u.IsActive,st.ClassId,st.BirthDate FROM Users u JOIN Roles r ON r.Id=u.RoleId
             LEFT JOIN Students st ON st.UserId=u.Id ORDER BY u.LastName,u.FirstName,u.Id
            """,
            [new("Login","Логин","text",64), new("Role","Роль","choice",Options:"roles"),
             new("LastName","Фамилия","text",80), new("FirstName","Имя","text",80),
             new("MiddleName","Отчество","text",80,false), new("Email","Эл. почта","text",160,false),
             new("Phone","Телефон","text",30,false), new("IsActive","Активна","bool"),
             new("ClassId","Класс ученика","choice",Required:false,Options:"classes"),
             new("BirthDate","Дата рождения ученика","date",Required:false),
             new("Password","Новый пароль","password",128,false)]),
        new("years","Учебные годы","AcademicYears","SELECT Id,Name,StartDate,EndDate,IsCurrent FROM AcademicYears ORDER BY StartDate DESC",
            [new("Name","Название","text",40),new("StartDate","Начало","date"),new("EndDate","Окончание","date"),new("IsCurrent","Текущий","bool")]),
        new("classes","Классы","Classes","""
            SELECT c.Id,c.Name,c.AcademicYearId,y.Name AcademicYear,c.HomeroomTeacherId
             FROM Classes c JOIN AcademicYears y ON y.Id=c.AcademicYearId ORDER BY y.StartDate DESC,c.Name
            """, [new("Name","Класс","text",40),new("AcademicYearId","Учебный год","choice",Options:"years"),
                new("HomeroomTeacherId","Классный руководитель","choice",Required:false,Options:"teachers")]),
        new("subjects","Предметы","Subjects","SELECT Id,Name FROM Subjects ORDER BY Name",
            [new("Name","Предмет","text",100)]),
        new("terms","Четверти","Terms","""
            SELECT t.Id,t.Name,t.AcademicYearId,y.Name AcademicYear,t.StartDate,t.EndDate,t.SortOrder
             FROM Terms t JOIN AcademicYears y ON y.Id=t.AcademicYearId ORDER BY y.StartDate DESC,t.SortOrder
            """, [new("Name","Название","text",40),new("AcademicYearId","Учебный год","choice",Options:"years"),
                new("StartDate","Начало","date"),new("EndDate","Окончание","date"),new("SortOrder","Номер четверти","number")]),
        new("assignments","Назначения учителей","TeacherAssignments","""
            SELECT a.Id,a.TeacherId,a.ClassId,a.SubjectId,a.AcademicYearId,a.ClassName,a.Subject,
             CONCAT(u.LastName,N' ',u.FirstName) Teacher FROM vTeacherClasses a JOIN Users u ON u.Id=a.UserId
             ORDER BY a.ClassName,a.Subject
            """, [new("TeacherId","Учитель","choice",Options:"teachers"),new("ClassId","Класс","choice",Options:"classes"),
                new("SubjectId","Предмет","choice",Options:"subjects")]),
        new("links","Связи с родителями","ParentStudent","""
            SELECT p.Id,p.ParentId,p.StudentId,p.Relation,CONCAT(up.LastName,N' ',up.FirstName) Parent,
             CONCAT(us.LastName,N' ',us.FirstName) Student FROM ParentStudent p JOIN Users up ON up.Id=p.ParentId
             JOIN Students s ON s.Id=p.StudentId JOIN Users us ON us.Id=s.UserId ORDER BY Parent,Student
            """, [new("ParentId","Родитель","choice",Options:"parents"),new("StudentId","Ученик","choice",Options:"students"),
                new("Relation","Степень родства","text",40)])
    ];

    static void MapAdmin(RouteGroupBuilder admin, Db db)
    {
        admin.MapGet("/schema", (HttpContext http, CancellationToken _) => Read(db, http, "Admin", (sql, actor) =>
            Task.FromResult(Directories.Select(d => new { d.Key, d.Name, d.Fields }))));
        admin.MapGet("/lookups", (HttpContext http, CancellationToken _) => Read(db, http, "Admin", async (sql, actor) => new
        {
            roles = await sql.Rows("SELECT Code Id,Name FROM Roles ORDER BY Id"),
            years = await sql.Rows("SELECT Id,Name FROM AcademicYears ORDER BY StartDate DESC"),
            classes = await sql.Rows("""
                SELECT c.Id,CONCAT(c.Name,N' · ',y.Name) Name FROM Classes c JOIN AcademicYears y ON y.Id=c.AcademicYearId
                ORDER BY y.StartDate DESC,c.Name
                """),
            teachers = await sql.Rows($"""
                SELECT t.Id,{FullName} Name FROM Teachers t JOIN Users u ON u.Id=t.UserId ORDER BY u.LastName,u.FirstName
                """),
            parents = await sql.Rows($"""
                SELECT u.Id,{FullName} Name FROM Users u JOIN Roles r ON r.Id=u.RoleId
                WHERE r.Code='Parent' ORDER BY u.LastName,u.FirstName
                """),
            students = await sql.Rows($"""
                SELECT s.Id,{FullName} Name FROM Students s JOIN Users u ON u.Id=s.UserId ORDER BY u.LastName,u.FirstName
                """),
            subjects = await sql.Rows("SELECT Id,Name FROM Subjects ORDER BY Name")
        }));
        admin.MapGet("/schedule", (int? classId, int? teacherId, int? dayOfWeek, HttpContext http) =>
            Read(db, http, "Admin", (sql, actor) => BrowseSchedule(sql, actor, classId, null, teacherId, dayOfWeek)));
        admin.MapPost("/schedule", (ScheduleBody body, HttpContext http) =>
            Read(db, http, "Admin", (sql, actor) => SaveSchedule(sql, actor, null, body), true));
        admin.MapPut("/schedule/{id:int}", (int id, ScheduleBody body, HttpContext http) =>
            Read(db, http, "Admin", (sql, actor) => SaveSchedule(sql, actor, id, body), true));
        admin.MapDelete("/schedule/{id:int}", (int id, HttpContext http) =>
            Read(db, http, "Admin", (sql, actor) => DeleteSchedule(sql, actor, id), true));
        admin.MapGet("/{kind}", (string kind, HttpContext http) =>
            Read(db, http, "Admin", (sql, _) => sql.Rows(FindDirectory(kind).Select)));
        admin.MapPost("/{kind}", (string kind, Dictionary<string, JsonElement> body, HttpContext http) =>
            Read(db, http, "Admin", (sql, actor) => SaveEntry(sql, actor, FindDirectory(kind), null, body), true));
        admin.MapPut("/{kind}/{id:int}", (string kind, int id, Dictionary<string, JsonElement> body, HttpContext http) =>
            Read(db, http, "Admin", (sql, actor) => SaveEntry(sql, actor, FindDirectory(kind), id, body), true));
        admin.MapDelete("/{kind}/{id:int}", (string kind, int id, HttpContext http) =>
            Read(db, http, "Admin", (sql, actor) => DeleteEntry(sql, actor, FindDirectory(kind), id), true));
    }

    static Directory FindDirectory(string key) => Directories.SingleOrDefault(x => x.Key == key)
        ?? throw new RequestError(404, "Справочник не найден.");

    static Dictionary<string, object?> Parse(Directory item, Dictionary<string, JsonElement> raw)
    {
        var source = new Dictionary<string, JsonElement>(raw, StringComparer.OrdinalIgnoreCase);
        var values = new Dictionary<string, object?>();
        foreach (var field in item.Fields)
        {
            string? value = source.TryGetValue(field.Key, out var element) && element.ValueKind != JsonValueKind.Null
                ? element.ToString().Trim() : null;
            if (string.IsNullOrEmpty(value) && !field.Required)
            {
                values[field.Key] = null;
                continue;
            }
            switch (field.Kind)
            {
                case "bool":
                    Require(bool.TryParse(value, out var flag), $"Проверьте поле «{field.Label}».");
                    values[field.Key] = flag;
                    break;
                case "date":
                    values[field.Key] = Date(value);
                    break;
                case "number":
                case "choice" when field.Options != "roles":
                    Require(int.TryParse(value, out var number) && number > 0, $"Проверьте поле «{field.Label}».");
                    values[field.Key] = number;
                    break;
                default:
                    values[field.Key] = Field(value, field.Max > 0 ? field.Max : 12, field.Label, field.Required);
                    break;
            }
        }
        return values;
    }

    static async Task<object> SaveEntry(Sql sql, Actor actor, Directory item, int? id, Dictionary<string, JsonElement> raw)
    {
        var value = Parse(item, raw);
        if (item.Key == "users") return await SaveUser(sql, actor, id, value);
        switch (item.Key)
        {
            case "assignments":
                var room = await sql.One("SELECT AcademicYearId FROM Classes WHERE Id=@id", ("id", value["ClassId"]));
                Require(room is not null, "Класс не найден.");
                value["AcademicYearId"] = room!["AcademicYearId"];
                break;
            case "terms":
                var year = await sql.One("SELECT StartDate,EndDate FROM AcademicYears WHERE Id=@id", ("id", value["AcademicYearId"]));
                var start = (DateTime)value["StartDate"]!;
                var end = (DateTime)value["EndDate"]!;
                Require(year is not null && start >= (DateTime)year["StartDate"]! && end <= (DateTime)year["EndDate"]!
                    && start <= end && (int)value["SortOrder"]! <= 4, "Проверьте номер четверти и её границы в пределах учебного года.");
                Require(await sql.One("""
                    SELECT TOP(1) Id FROM Terms WHERE AcademicYearId=@year AND (@id IS NULL OR Id<>@id)
                     AND StartDate<=@end AND EndDate>=@start
                    """, ("year", value["AcademicYearId"]), ("id", id), ("start", start), ("end", end)) is null,
                    "Четверть пересекается с другим учебным периодом.");
                break;
            case "years":
                Require((DateTime)value["StartDate"]! <= (DateTime)value["EndDate"]!, "Дата начала должна быть раньше даты окончания.");
                var bounds = await sql.One("""
                    SELECT AcademicYears.StartDate,AcademicYears.EndDate,
                     CASE WHEN EXISTS(SELECT 1 FROM Schedule WHERE AcademicYearId=@id) OR
                     EXISTS(SELECT 1 FROM Terms WHERE AcademicYearId=@id) THEN 1 ELSE 0 END HasData
                    FROM AcademicYears WHERE Id=@id
                    """, ("id", id));
                Require(bounds is null || Number(bounds,"HasData") == 0 ||
                    (Equals(bounds["StartDate"],value["StartDate"]) && Equals(bounds["EndDate"],value["EndDate"])),
                    "Изменение дат года недоступно после создания четвертей или расписания.");
                if ((bool)value["IsCurrent"]!)
                    await sql.Exec("UPDATE AcademicYears SET IsCurrent=0 WHERE IsCurrent=1 AND (@id IS NULL OR Id<>@id)", ("id", id));
                break;
            case "links":
                Require(await sql.One("SELECT u.Id FROM Users u JOIN Roles r ON r.Id=u.RoleId WHERE r.Code='Parent' AND u.Id=@id",
                    ("id", value["ParentId"])) is not null, "Выберите учётную запись родителя.");
                break;
        }

        // SQL identifiers come exclusively from the directory definitions. Request values are parameters.
        var columns = value.Keys.ToArray();
        var parameters = value.Select(x => (x.Key, x.Value)).Append(("id", id)).ToArray();
        var statement = id.HasValue
            ? $"UPDATE {item.Table} SET {string.Join(",", columns.Select(c => $"[{c}]=@{c}"))} OUTPUT INSERTED.Id WHERE Id=@id"
            : $"INSERT {item.Table}({string.Join(",", columns.Select(c => $"[{c}]"))}) OUTPUT INSERTED.Id VALUES({string.Join(",", columns.Select(c => "@" + c))})";
        var saved = await sql.One(statement, parameters) ?? throw new RequestError(404, "Запись не найдена.");
        await sql.Audit(actor.Id, id.HasValue ? "Update" : "Create", item.Table, Number(saved,"Id"));
        return new { id = Number(saved,"Id") };
    }

    static async Task<object> SaveUser(Sql sql, Actor actor, int? id, Dictionary<string, object?> value)
    {
        var login = ((string)value["Login"]!).ToLowerInvariant();
        Require(Regex.IsMatch(login, @"^[a-z0-9._-]{3,64}$"), "Логин должен содержать 3–64 латинские буквы, цифры, точки, дефисы или подчёркивания.");
        var password = value["Password"] as string;
        Require((id.HasValue && password is null) || password?.Length is >= 12 and <= 128,
            "Пароль должен содержать от 12 до 128 символов.");
        var role = await sql.One("SELECT Id,Code FROM Roles WHERE Code=@role", ("role",value["Role"]))
            ?? throw new RequestError(400, "Выберите роль.");
        string code = (string)role["Code"]!;
        bool active = (bool)value["IsActive"]!;
        Require(id != actor.Id || active, "Нельзя отключить свою учётную запись.");
        if (code == "Student") Require(value["ClassId"] is int, "Выберите класс ученика.");
        if (id.HasValue)
        {
            var old = await sql.One("SELECT RoleId FROM Users WHERE Id=@id", ("id", id))
                ?? throw new RequestError(404, "Пользователь не найден.");
            Require(Number(old, "RoleId") == Number(role, "Id"), "Роль существующей учётной записи изменить нельзя.");
            if (code == "Student")
                Require(await sql.One("""
                    SELECT s.Id FROM Students s WHERE s.UserId=@id AND s.ClassId<>@class AND
                     (EXISTS(SELECT 1 FROM Grades WHERE StudentId=s.Id) OR EXISTS(SELECT 1 FROM FinalGrades WHERE StudentId=s.Id))
                    """, ("id", id), ("class", value["ClassId"])) is null,
                    "Перевод ученика с выставленными оценками недоступен.");
        }
        (string,object?)[] fields = [("id", id),("login", login),("role", Number(role,"Id")),
            ("hash", password is null ? null : Passwords.Hash(password)),("last",value["LastName"]),
            ("first",value["FirstName"]),("middle",value["MiddleName"]),("email",value["Email"]),
            ("phone",value["Phone"]),("active",active)];
        var row = id.HasValue ? await sql.One("""
            UPDATE Users SET Login=@login,PasswordHash=COALESCE(@hash,PasswordHash),LastName=@last,FirstName=@first,
             MiddleName=@middle,Email=@email,Phone=@phone,IsActive=@active,UpdatedAt=SYSUTCDATETIME()
             OUTPUT INSERTED.Id WHERE Id=@id
            """, fields) : await sql.One("""
            INSERT Users(RoleId,Login,PasswordHash,LastName,FirstName,MiddleName,Email,Phone,IsActive)
             OUTPUT INSERTED.Id VALUES(@role,@login,@hash,@last,@first,@middle,@email,@phone,@active)
            """, fields);
        int saved = Number(row!, "Id");
        if (!id.HasValue && code == "Teacher")
            await sql.Exec("INSERT Teachers(UserId) VALUES(@id)", ("id", saved));
        if (code == "Student")
            await sql.Exec(id.HasValue ? "UPDATE Students SET ClassId=@class,BirthDate=@birth WHERE UserId=@id"
                : "INSERT Students(UserId,ClassId,BirthDate) VALUES(@id,@class,@birth)",
                ("id", saved), ("class",value["ClassId"]), ("birth",value["BirthDate"]));
        if (id.HasValue && (password is not null || !active))
            await sql.Exec("DELETE Sessions WHERE UserId=@id", ("id", saved));
        await sql.Audit(actor.Id, id.HasValue ? "Update" : "Create", "Users", saved);
        return new { id = saved };
    }

    static async Task<object> DeleteEntry(Sql sql, Actor actor, Directory item, int id)
    {
        int count;
        if (item.Key == "users")
        {
            Require(id != actor.Id, "Нельзя отключить свою учётную запись.");
            count = await sql.Exec("UPDATE Users SET IsActive=0,UpdatedAt=SYSUTCDATETIME() WHERE Id=@id", ("id", id));
            await sql.Exec("DELETE Sessions WHERE UserId=@id", ("id", id));
        }
        else count = await sql.Exec($"DELETE FROM {item.Table} WHERE Id=@id", ("id", id));
        if (count == 0) throw new RequestError(404, "Запись не найдена.");
        await sql.Audit(actor.Id, item.Key == "users" ? "Deactivate" : "Delete", item.Table, id);
        return new { ok = true };
    }
}

using System.Globalization;
using System.Text.Json;
using Row = System.Collections.Generic.Dictionary<string, object?>;

static partial class Api
{
    static async Task<Row> Assignment(Sql sql, Actor actor, int classId, int subjectId)
    {
        return await sql.One("""
            SELECT ClassId,SubjectId,TeacherId,AcademicYearId FROM vTeacherClasses
            WHERE ClassId=@class AND SubjectId=@subject AND (@admin=1 OR UserId=@user)
            """, ("class", classId), ("subject", subjectId), ("user", actor.Id), ("admin", actor.Role == "Admin"))
            ?? throw new RequestError(403, "Этот предмет в выбранном классе вам недоступен.");
    }

    static Task<List<Row>> BrowseSchedule(Sql sql, Actor actor, int? classId, int? subjectId, int? teacherId, int? day) =>
        sql.Rows(ScheduleInfo + """
             WHERE (@admin=1 OR t.UserId=@user) AND (@class IS NULL OR s.ClassId=@class)
              AND (@subject IS NULL OR s.SubjectId=@subject) AND (@teacher IS NULL OR s.TeacherId=@teacher)
              AND (@day IS NULL OR s.DayOfWeek=@day)
             ORDER BY s.DayOfWeek,s.StartTime,c.Name
            """, ("admin", actor.Role == "Admin"), ("user", actor.Id), ("class", classId), ("subject", subjectId),
            ("teacher", teacherId), ("day", day));

    static async Task<object> SaveSchedule(Sql sql, Actor actor, int? id, ScheduleBody body)
    {
        var assignment = await Assignment(sql, actor, body.ClassId, body.SubjectId);
        var teacher = Number(assignment, "TeacherId");
        var year = Number(assignment, "AcademicYearId");
        Require(body.TeacherId == teacher, "Выберите учителя, назначенного на предмет.");
        Require(body.DayOfWeek is >= 1 and <= 7 && body.LessonNumber is >= 1 and <= 12, "Проверьте день недели и номер урока.");
        var start = TimeSpan.TryParseExact(body.StartTime, @"hh\:mm", CultureInfo.InvariantCulture, out var from);
        var end = TimeSpan.TryParseExact(body.EndTime, @"hh\:mm", CultureInfo.InvariantCulture, out var to);
        Require(start && end && from < to, "Введите время начала и окончания в формате ЧЧ:ММ.");
        var room = Field(body.Room, 50, "Кабинет", true);
        var previous = id.HasValue ? await CheckedSchedule(sql, actor, id.Value) : null;
        var rebuild = previous is not null && (Number(previous, "DayOfWeek") != body.DayOfWeek
            || Number(previous, "ClassId") != body.ClassId || Number(previous, "SubjectId") != body.SubjectId
            || Number(previous, "TeacherId") != teacher || Number(previous, "AcademicYearId") != year);
        if (rebuild) await RequireNoGrades(sql, id!.Value);
        var overlap = await sql.One("""
            SELECT TOP(1) s.Id FROM Schedule s JOIN AcademicYears y ON y.Id=s.AcademicYearId
            JOIN AcademicYears newYear ON newYear.Id=@year
            WHERE (@id IS NULL OR s.Id<>@id) AND s.DayOfWeek=@day
             AND y.StartDate<=newYear.EndDate AND newYear.StartDate<=y.EndDate
             AND ((s.ClassId=@class AND s.LessonNumber=@slot) OR
             (s.StartTime<@to AND s.EndTime>@from AND (s.ClassId=@class OR s.TeacherId=@teacher OR s.Room=@room)))
            """, ("id", id), ("class", body.ClassId), ("teacher", teacher), ("room", room),
            ("day", body.DayOfWeek), ("slot", body.LessonNumber), ("from", from), ("to", to), ("year", year));
        Require(overlap is null, "Урок пересекается с расписанием класса, учителя или кабинета.");
        (string, object?)[] fields = [("id", id), ("class", body.ClassId), ("subject", body.SubjectId), ("teacher", teacher),
            ("year", year), ("day", body.DayOfWeek), ("slot", body.LessonNumber), ("from", from), ("to", to), ("room", room)];
        if (rebuild) await sql.Exec("DELETE LessonDates WHERE ScheduleId=@id", ("id", id));
        var row = id.HasValue ? await sql.One("""
            UPDATE Schedule SET ClassId=@class,SubjectId=@subject,TeacherId=@teacher,AcademicYearId=@year,DayOfWeek=@day,
             LessonNumber=@slot,StartTime=@from,EndTime=@to,Room=@room OUTPUT INSERTED.Id WHERE Id=@id
            """, fields) : await sql.One("""
            INSERT Schedule(ClassId,SubjectId,TeacherId,AcademicYearId,DayOfWeek,LessonNumber,StartTime,EndTime,Room)
            OUTPUT INSERTED.Id VALUES(@class,@subject,@teacher,@year,@day,@slot,@from,@to,@room)
            """, fields);
        var savedId = Number(row!, "Id");
        if (!id.HasValue || rebuild) await sql.Exec("EXEC SeedLessonDates @scheduleId=@id", ("id", savedId));
        await sql.Audit(actor.Id, id.HasValue ? "Update" : "Create", "Schedule", savedId);
        return new { id = savedId };
    }

    static async Task<Row> CheckedSchedule(Sql sql, Actor actor, int id)
    {
        var old = await sql.One("SELECT * FROM Schedule WHERE Id=@id", ("id", id))
            ?? throw new RequestError(404, "Урок не найден.");
        await Assignment(sql, actor, Number(old, "ClassId"), Number(old, "SubjectId"));
        return old;
    }

    static async Task RequireNoGrades(Sql sql, int id) => Require(await sql.One("""
        SELECT TOP(1) g.Id FROM Grades g JOIN LessonDates d ON d.Id=g.LessonDateId WHERE d.ScheduleId=@id
        """, ("id", id)) is null, "У урока есть оценки. Сначала перенесите или удалите связанные оценки.");

    static async Task<object> DeleteSchedule(Sql sql, Actor actor, int id)
    {
        await CheckedSchedule(sql, actor, id);
        await RequireNoGrades(sql, id);
        await sql.Exec("DELETE Schedule WHERE Id=@id", ("id", id));
        await sql.Audit(actor.Id, "Delete", "Schedule", id);
        return new { ok = true };
    }

    static Task<List<Row>> Roster(Sql sql, int classId) => sql.Rows($"""
        SELECT st.Id,{FullName} Name FROM Students st JOIN Users u ON u.Id=st.UserId
        WHERE st.ClassId=@class AND u.IsActive=1 ORDER BY u.LastName,u.FirstName,st.Id
        """, ("class", classId));

    static async Task<Row> ReadTerm(Sql sql, int id, int year) =>
        await sql.One("SELECT StartDate,EndDate FROM Terms WHERE Id=@id AND AcademicYearId=@year", ("id", id), ("year", year))
        ?? throw new RequestError(400, "Четверть не относится к учебному году класса.");

    static async Task<object> Gradebook(Sql sql, Actor actor, int classId, int subjectId, int? termId, string? from, string? to)
    {
        var assignment = await Assignment(sql, actor, classId, subjectId);
        var (start, end) = Dates(from, to, 120);
        if (termId.HasValue)
        {
            var term = await ReadTerm(sql, termId.Value, Number(assignment, "AcademicYearId"));
            if ((DateTime)term["StartDate"]! > start) start = (DateTime)term["StartDate"]!;
            if ((DateTime)term["EndDate"]! < end) end = (DateTime)term["EndDate"]!;
        }
        var pupils = await Roster(sql, classId);
        var lessons = await sql.Rows("""
            SELECT d.Id,d.[Date],s.LessonNumber FROM LessonDates d JOIN Schedule s ON s.Id=d.ScheduleId
            WHERE s.ClassId=@class AND s.SubjectId=@subject AND d.IsCancelled=0
             AND d.[Date] BETWEEN @from AND @to ORDER BY d.[Date],s.LessonNumber
            """, ("class", classId), ("subject", subjectId), ("from", start), ("to", end));
        var grades = await sql.Rows("""
            SELECT g.Id,g.StudentId,g.LessonDateId,g.Value,g.Comment FROM Grades g
            JOIN LessonDates d ON d.Id=g.LessonDateId JOIN Schedule s ON s.Id=d.ScheduleId
            WHERE s.ClassId=@class AND s.SubjectId=@subject AND d.IsCancelled=0 AND d.[Date] BETWEEN @from AND @to
            """, ("class", classId), ("subject", subjectId), ("from", start), ("to", end));
        return new { students = pupils, lessons, grades };
    }

    static async Task<Row> GradeScope(Sql sql, Actor actor, int student, int lesson)
    {
        var row = await sql.One("""
            SELECT sc.ClassId,sc.SubjectId,st.ClassId StudentClassId,d.IsCancelled
            FROM LessonDates d JOIN Schedule sc ON sc.Id=d.ScheduleId
            CROSS JOIN Students st JOIN Users u ON u.Id=st.UserId
            WHERE d.Id=@lesson AND st.Id=@student AND u.IsActive=1
            """, ("lesson", lesson), ("student", student)) ?? throw new RequestError(404, "Урок или ученик не найден.");
        await Assignment(sql, actor, Number(row, "ClassId"), Number(row, "SubjectId"));
        Require(Number(row, "ClassId") == Number(row, "StudentClassId"), "Ученик не относится к классу этого урока.");
        return row;
    }

    static async Task<object> SaveGrade(Sql sql, Actor actor, int? id, GradeBody body)
    {
        Require(body.Value is >= 2 and <= 5, "Оценка должна быть от 2 до 5.");
        var comment = Field(body.Comment, 500, "Комментарий");
        var scope = await GradeScope(sql, actor, body.StudentId, body.LessonDateId);
        Require(!(bool)scope["IsCancelled"]!, "Урок отменён.");
        Row? old = null;
        if (id.HasValue)
        {
            old = await FindGrade(sql, actor, id.Value);
            Require(body.StudentId == Number(old, "StudentId") && body.LessonDateId == Number(old, "LessonDateId"),
                "Ученик и урок ранее выставленной оценки не меняются.");
        }
        var row = id.HasValue ? await sql.One("""
            UPDATE Grades SET Value=@value,Comment=@comment,UpdatedAt=SYSUTCDATETIME() OUTPUT INSERTED.Id WHERE Id=@id
            """, ("id", id), ("value", body.Value), ("comment", comment)) : await sql.One("""
            INSERT Grades(StudentId,LessonDateId,Value,Comment,CreatedByUserId) OUTPUT INSERTED.Id
            VALUES(@student,@lesson,@value,@comment,@user)
            """, ("student", body.StudentId), ("lesson", body.LessonDateId), ("value", body.Value), ("comment", comment), ("user", actor.Id));
        int saved = Number(row!, "Id");
        await sql.Audit(actor.Id, id.HasValue ? "Update" : "Create", "Grades", saved,
            JsonSerializer.Serialize(new { previous = old?["Value"], value = body.Value }));
        return new { id = saved };
    }

    static async Task<Row> FindGrade(Sql sql, Actor actor, int id)
    {
        var row = await sql.One("""
            SELECT g.StudentId,g.LessonDateId,g.Value,s.ClassId,s.SubjectId FROM Grades g
            JOIN LessonDates d ON d.Id=g.LessonDateId JOIN Schedule s ON s.Id=d.ScheduleId WHERE g.Id=@id
            """, ("id", id)) ?? throw new RequestError(404, "Оценка не найдена.");
        await Assignment(sql, actor, Number(row, "ClassId"), Number(row, "SubjectId"));
        return row;
    }

    static async Task<object> DeleteGrade(Sql sql, Actor actor, int id)
    {
        var old = await FindGrade(sql, actor, id);
        await sql.Exec("DELETE Grades WHERE Id=@id", ("id", id));
        await sql.Audit(actor.Id, "Delete", "Grades", id, JsonSerializer.Serialize(old));
        return new { ok = true };
    }

    static async Task<List<Row>> FinalRows(Sql sql, Actor actor, int classId, int subjectId, int? termId)
    {
        var a = await Assignment(sql, actor, classId, subjectId);
        int year = Number(a, "AcademicYearId");
        var term = termId.HasValue ? await ReadTerm(sql, termId.Value, year) : null;
        return await sql.Rows($"""
            SELECT st.Id StudentId,{FullName} Name,avg.Value Average,CONVERT(int,ROUND(avg.Value,0)) Recommended,
             saved.FinalValue,saved.IsOverride,saved.Comment,saved.UpdatedAt
            FROM Students st JOIN Users u ON u.Id=st.UserId
            LEFT JOIN FinalGrades saved ON saved.StudentId=st.Id AND saved.SubjectId=@subject AND saved.AcademicYearId=@year
              AND (saved.TermId=@term OR (saved.IsAnnual=1 AND @term IS NULL))
            OUTER APPLY(
              SELECT AVG(CONVERT(decimal(12,6),src.Value)) Value FROM (
                SELECT g.Value FROM vCurrentGrades g
                WHERE @term IS NOT NULL AND g.StudentId=st.Id AND g.SubjectId=@subject AND g.[Date] BETWEEN @from AND @to
                UNION ALL
                SELECT f.FinalValue FROM FinalGrades f
                WHERE @term IS NULL AND f.StudentId=st.Id AND f.SubjectId=@subject AND f.AcademicYearId=@year AND f.IsAnnual=0
              ) src
            ) avg
            WHERE st.ClassId=@class AND u.IsActive=1 ORDER BY u.LastName,u.FirstName,st.Id
            """, ("class", classId), ("subject", subjectId), ("year", year), ("term", termId),
            ("from", term?["StartDate"]), ("to", term?["EndDate"]));
    }

    static async Task<object> SaveFinal(Sql sql, Actor actor, FinalBody body)
    {
        var a = await Assignment(sql, actor, body.ClassId, body.SubjectId);
        int year = Number(a, "AcademicYearId");
        var rows = await FinalRows(sql, actor, body.ClassId, body.SubjectId, body.TermId);
        var row = rows.SingleOrDefault(r => Number(r, "StudentId") == body.StudentId)
            ?? throw new RequestError(404, "Ученик не найден в выбранном классе.");
        var recommendation = (int?)row["Recommended"];
        var value = body.Value ?? recommendation;
        Require(value is >= 2 and <= 5, "Нет рекомендации. Введите оценку от 2 до 5.");
        var comment = Field(body.Comment, 500, "Комментарий");
        bool overridden = value != recommendation;
        var saved = await sql.One("""
            DECLARE @id int=(SELECT Id FROM FinalGrades WHERE StudentId=@student AND SubjectId=@subject AND AcademicYearId=@year
             AND (TermId=@term OR (@term IS NULL AND IsAnnual=1)));
            IF @id IS NULL
            BEGIN
             INSERT FinalGrades(StudentId,SubjectId,AcademicYearId,TermId,IsAnnual,AverageValue,FinalValue,IsOverride,Comment,UpdatedByUserId)
             VALUES(@student,@subject,@year,@term,@annual,@average,@value,@override,@comment,@user);
             SET @id=CONVERT(int,SCOPE_IDENTITY());
            END
            ELSE UPDATE FinalGrades SET AverageValue=@average,FinalValue=@value,IsOverride=@override,Comment=@comment,
                 UpdatedByUserId=@user,UpdatedAt=SYSUTCDATETIME() WHERE Id=@id;
            SELECT @id Id;
            """, ("student", body.StudentId), ("subject", body.SubjectId), ("year", year), ("term", body.TermId),
            ("annual", !body.TermId.HasValue), ("average", row["Average"]), ("value", value), ("override", overridden),
            ("comment", comment), ("user", actor.Id));
        await sql.Audit(actor.Id, "Approve", "FinalGrades", Number(saved!, "Id"),
            JsonSerializer.Serialize(new { previous = row["FinalValue"], value }));
        return new { id = Number(saved!, "Id") };
    }
}

IF EXISTS(SELECT 1 FROM Users) OR EXISTS(SELECT 1 FROM AcademicYears)
 THROW 50001,N'Для демонстрационного наполнения нужна пустая база.',1;

DECLARE @startYear int=YEAR(GETDATE())-CASE WHEN MONTH(GETDATE())<9 THEN 1 ELSE 0 END;
DECLARE @start date=DATEFROMPARTS(@startYear,9,1), @end date=DATEFROMPARTS(@startYear+1,8,31);
INSERT AcademicYears(Name,StartDate,EndDate,IsCurrent)
VALUES(CONCAT(@startYear,'/',@startYear+1),@start,@end,1);
DECLARE @year int=SCOPE_IDENTITY();
INSERT Terms(AcademicYearId,Name,StartDate,EndDate,SortOrder) VALUES
 (@year,N'1 четверть',@start,DATEFROMPARTS(@startYear,10,31),1),
 (@year,N'2 четверть',DATEFROMPARTS(@startYear,11,1),DATEFROMPARTS(@startYear,12,31),2),
 (@year,N'3 четверть',DATEFROMPARTS(@startYear+1,1,1),DATEFROMPARTS(@startYear+1,3,31),3),
 (@year,N'4 четверть',DATEFROMPARTS(@startYear+1,4,1),@end,4);
INSERT Users(RoleId,Login,PasswordHash,LastName,FirstName)
SELECT r.Id,v.Login,v.Hash,v.LastName,v.FirstName
FROM (VALUES
 ('Admin','admin',@admin,N'Орлов',N'Андрей'),
 ('Teacher','teacher',@teacher,N'Белова',N'Елена'),
 ('Teacher','teacher2',@teacher2,N'Миронов',N'Павел'),
 ('Teacher','teacher3',@teacher3,N'Рощина',N'Ирина'),
 ('Student','student',@student,N'Лебедева',N'Анна'),
 ('Student','student2',@student2,N'Волков',N'Михаил'),
 ('Student','student3',@student3,N'Соколова',N'Мария'),
 ('Student','student4',@student4,N'Лебедев',N'Даниил'),
 ('Student','student5',@student5,N'Игнатьев',N'Глеб'),
 ('Student','student6',@student6,N'Котова',N'Ольга'),
 ('Parent','parent',@parent,N'Лебедева',N'Виктория'),
 ('Parent','parent2',@parent2,N'Волкова',N'Софья')
) v(Role,Login,Hash,LastName,FirstName) JOIN Roles r ON r.Code=v.Role;
INSERT Teachers(UserId) SELECT u.Id FROM Users u JOIN Roles r ON r.Id=u.RoleId WHERE r.Code='Teacher';
DECLARE @teacherId int=(SELECT t.Id FROM Teachers t JOIN Users u ON u.Id=t.UserId WHERE u.Login='teacher');
DECLARE @teacher2Id int=(SELECT t.Id FROM Teachers t JOIN Users u ON u.Id=t.UserId WHERE u.Login='teacher2');
DECLARE @teacher3Id int=(SELECT t.Id FROM Teachers t JOIN Users u ON u.Id=t.UserId WHERE u.Login='teacher3');
INSERT Classes(AcademicYearId,Name,HomeroomTeacherId) VALUES(@year,N'7А',@teacherId),(@year,N'7Б',@teacher2Id);
DECLARE @a int=(SELECT Id FROM Classes WHERE Name=N'7А'),@b int=(SELECT Id FROM Classes WHERE Name=N'7Б');
INSERT Students(UserId,ClassId)
SELECT u.Id,CASE WHEN u.Login IN ('student','student2','student3') THEN @a ELSE @b END
FROM Users u JOIN Roles r ON r.Id=u.RoleId WHERE r.Code='Student';
INSERT ParentStudent(ParentId,StudentId,Relation)
SELECT p.Id,s.Id,N'Мать'
FROM (VALUES ('parent','student'),('parent','student4'),('parent2','student2')) v(ParentLogin,StudentLogin)
JOIN Users p ON p.Login=v.ParentLogin JOIN Users u ON u.Login=v.StudentLogin JOIN Students s ON s.UserId=u.Id;
INSERT Subjects(Name) VALUES(N'Математика'),(N'Русский язык'),(N'История'),(N'Информатика'),(N'Литература');
DECLARE @math int=(SELECT Id FROM Subjects WHERE Name=N'Математика'),
 @russian int=(SELECT Id FROM Subjects WHERE Name=N'Русский язык'),
 @history int=(SELECT Id FROM Subjects WHERE Name=N'История'),
 @it int=(SELECT Id FROM Subjects WHERE Name=N'Информатика'),
 @lit int=(SELECT Id FROM Subjects WHERE Name=N'Литература');
INSERT TeacherAssignments(TeacherId,ClassId,SubjectId,AcademicYearId)
SELECT v.TeacherId,c.ClassId,v.SubjectId,@year FROM
 (VALUES (@teacherId,@math),(@teacherId,@it),(@teacher2Id,@russian),(@teacher2Id,@lit),(@teacher3Id,@history))
 v(TeacherId,SubjectId) CROSS JOIN (VALUES (@a),(@b)) c(ClassId);
INSERT Schedule(AcademicYearId,ClassId,SubjectId,TeacherId,DayOfWeek,LessonNumber,StartTime,EndTime,Room)
SELECT @year,c.ClassId,v.SubjectId,v.TeacherId,v.DayNo,v.Slot+c.OffsetNo,
 DATEADD(minute,c.OffsetNo*60,CAST(v.StartAt AS time(0))),
 DATEADD(minute,c.OffsetNo*60,CAST(v.EndAt AS time(0))),v.Room
FROM (VALUES
 (1,1,@math,@teacherId,'08:30','09:15','204'), (1,2,@russian,@teacher2Id,'09:25','10:10','107'),
 (1,3,@it,@teacherId,'10:25','11:10','312'), (2,1,@history,@teacher3Id,'08:30','09:15','206'),
 (2,2,@lit,@teacher2Id,'09:25','10:10','107'), (3,1,@russian,@teacher2Id,'08:30','09:15','107'),
 (3,2,@math,@teacherId,'09:25','10:10','204'), (3,3,@history,@teacher3Id,'10:25','11:10','206'),
 (4,1,@it,@teacherId,'08:30','09:15','312'), (4,2,@lit,@teacher2Id,'09:25','10:10','107'),
 (5,1,@math,@teacherId,'08:30','09:15','204'), (5,2,@russian,@teacher2Id,'09:25','10:10','107'),
 (5,3,@history,@teacher3Id,'10:25','11:10','206')) v(DayNo,Slot,SubjectId,TeacherId,StartAt,EndAt,Room)
CROSS JOIN (VALUES (@a,0),(@b,4)) c(ClassId,OffsetNo);
DECLARE @scheduleId int;
DECLARE items CURSOR LOCAL FAST_FORWARD FOR SELECT Id FROM Schedule;
OPEN items; FETCH NEXT FROM items INTO @scheduleId;
WHILE @@FETCH_STATUS=0
BEGIN
 EXEC SeedLessonDates @scheduleId;
 FETCH NEXT FROM items INTO @scheduleId;
END;
CLOSE items; DEALLOCATE items;
DECLARE @today date=CAST(GETDATE() AS date), @recentStart date=DATEADD(day,-18,CAST(GETDATE() AS date));
INSERT Grades(LessonDateId,StudentId,Value,Comment,CreatedByUserId)
SELECT d.Id,st.Id,3+(st.Id+d.Id)%3,CASE WHEN d.Id%3=0 THEN N'Классная работа' ELSE NULL END,t.UserId
FROM LessonDates d JOIN Schedule s ON s.Id=d.ScheduleId JOIN Students st ON st.ClassId=s.ClassId
JOIN Teachers t ON t.Id=s.TeacherId
WHERE (d.[Date] BETWEEN @recentStart AND @today OR d.[Date] BETWEEN @start AND DATEADD(day,10,@start))
 AND (d.Id+st.Id)%3<>0;
INSERT FinalGrades(StudentId,SubjectId,AcademicYearId,TermId,IsAnnual,AverageValue,FinalValue,IsOverride,UpdatedByUserId)
SELECT g.StudentId,@math,@year,k.Id,0,AVG(CONVERT(decimal(7,4),g.Value)),
 ROUND(AVG(CONVERT(decimal(7,4),g.Value)),0),0,t.UserId
FROM Grades g JOIN LessonDates d ON d.Id=g.LessonDateId JOIN Schedule s ON s.Id=d.ScheduleId
JOIN Terms k ON k.AcademicYearId=@year AND k.SortOrder=1 AND d.[Date] BETWEEN k.StartDate AND k.EndDate
JOIN Teachers t ON t.Id=s.TeacherId WHERE s.SubjectId=@math
GROUP BY g.StudentId,k.Id,t.UserId;

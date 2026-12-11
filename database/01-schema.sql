USE master;
IF DB_ID(N'SchoolDiaryDB') IS NULL CREATE DATABASE SchoolDiaryDB;
GO
USE SchoolDiaryDB;
GO
SET XACT_ABORT ON;
IF OBJECT_ID('dbo.Roles') IS NOT NULL RETURN;
BEGIN TRANSACTION;
CREATE TABLE Roles(Id int IDENTITY PRIMARY KEY, Code varchar(12) NOT NULL UNIQUE, Name nvarchar(40) NOT NULL);
INSERT Roles(Code,Name) VALUES ('Admin',N'Администратор'),('Teacher',N'Учитель'),('Student',N'Ученик'),('Parent',N'Родитель');
CREATE TABLE Users(
 Id int IDENTITY PRIMARY KEY, RoleId int NOT NULL REFERENCES Roles, Login nvarchar(64) NOT NULL UNIQUE,
 PasswordHash nvarchar(256) NOT NULL, LastName nvarchar(80) NOT NULL, FirstName nvarchar(80) NOT NULL,
 MiddleName nvarchar(80) NULL, Email nvarchar(160) NULL, Phone nvarchar(30) NULL,
 IsActive bit NOT NULL DEFAULT 1, CreatedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME(),
 UpdatedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME()
);
CREATE TABLE AcademicYears(
 Id int IDENTITY PRIMARY KEY, Name nvarchar(40) NOT NULL UNIQUE, StartDate date NOT NULL, EndDate date NOT NULL,
 IsCurrent bit NOT NULL DEFAULT 0, CHECK(StartDate<=EndDate)
);
CREATE UNIQUE INDEX UX_Years_Current ON AcademicYears(IsCurrent) WHERE IsCurrent=1;
CREATE TABLE Terms(
 Id int IDENTITY PRIMARY KEY, AcademicYearId int NOT NULL REFERENCES AcademicYears, Name nvarchar(40) NOT NULL,
 StartDate date NOT NULL, EndDate date NOT NULL, SortOrder int NOT NULL CHECK(SortOrder BETWEEN 1 AND 4),
 CHECK(StartDate<=EndDate), UNIQUE(AcademicYearId,SortOrder), UNIQUE(Id,AcademicYearId)
);
CREATE TABLE Teachers(Id int IDENTITY PRIMARY KEY, UserId int NOT NULL UNIQUE REFERENCES Users);
CREATE TABLE Classes(
 Id int IDENTITY PRIMARY KEY, AcademicYearId int NOT NULL REFERENCES AcademicYears, Name nvarchar(40) NOT NULL,
 HomeroomTeacherId int NULL REFERENCES Teachers, UNIQUE(AcademicYearId,Name), UNIQUE(Id,AcademicYearId)
);
CREATE TABLE Students(
 Id int IDENTITY PRIMARY KEY, UserId int NOT NULL UNIQUE REFERENCES Users, ClassId int NOT NULL REFERENCES Classes, BirthDate date NULL
);
CREATE TABLE ParentStudent(
 Id int IDENTITY PRIMARY KEY, ParentId int NOT NULL REFERENCES Users, StudentId int NOT NULL REFERENCES Students,
 Relation nvarchar(40) NOT NULL, UNIQUE(ParentId,StudentId)
);
CREATE TABLE Subjects(Id int IDENTITY PRIMARY KEY, Name nvarchar(100) NOT NULL UNIQUE);
CREATE TABLE TeacherAssignments(
 Id int IDENTITY PRIMARY KEY, TeacherId int NOT NULL REFERENCES Teachers, ClassId int NOT NULL,
 SubjectId int NOT NULL REFERENCES Subjects, AcademicYearId int NOT NULL REFERENCES AcademicYears,
 FOREIGN KEY(ClassId,AcademicYearId) REFERENCES Classes(Id,AcademicYearId),
 UNIQUE(ClassId,SubjectId,AcademicYearId), UNIQUE(TeacherId,ClassId,SubjectId,AcademicYearId)
);
CREATE TABLE Schedule(
 Id int IDENTITY PRIMARY KEY, AcademicYearId int NOT NULL REFERENCES AcademicYears, ClassId int NOT NULL,
 SubjectId int NOT NULL REFERENCES Subjects, TeacherId int NOT NULL REFERENCES Teachers,
 DayOfWeek int NOT NULL CHECK(DayOfWeek BETWEEN 1 AND 7),
 LessonNumber int NOT NULL CHECK(LessonNumber BETWEEN 1 AND 12),
 StartTime time(0) NOT NULL, EndTime time(0) NOT NULL, Room nvarchar(50) NOT NULL,
 CHECK(StartTime<EndTime), UNIQUE(ClassId,DayOfWeek,LessonNumber),
 FOREIGN KEY(TeacherId,ClassId,SubjectId,AcademicYearId)
  REFERENCES TeacherAssignments(TeacherId,ClassId,SubjectId,AcademicYearId)
);
CREATE TABLE LessonDates(
 Id int IDENTITY PRIMARY KEY, ScheduleId int NOT NULL REFERENCES Schedule ON DELETE CASCADE,
 [Date] date NOT NULL, Topic nvarchar(160) NULL, IsCancelled bit NOT NULL DEFAULT 0, UNIQUE(ScheduleId,[Date])
);
CREATE TABLE Grades(
 Id int IDENTITY PRIMARY KEY, LessonDateId int NOT NULL REFERENCES LessonDates, StudentId int NOT NULL REFERENCES Students,
 Value int NOT NULL CHECK(Value BETWEEN 2 AND 5), Comment nvarchar(500) NULL, CreatedByUserId int NOT NULL REFERENCES Users,
 CreatedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME(), UpdatedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME(),
 UNIQUE(LessonDateId,StudentId)
);
CREATE INDEX IX_Grades_Student ON Grades(StudentId,LessonDateId);
CREATE TABLE FinalGrades(
 Id int IDENTITY PRIMARY KEY, StudentId int NOT NULL REFERENCES Students, SubjectId int NOT NULL REFERENCES Subjects,
 AcademicYearId int NOT NULL REFERENCES AcademicYears, TermId int NULL, IsAnnual bit NOT NULL,
 AverageValue decimal(7,4) NULL, FinalValue int NOT NULL CHECK(FinalValue BETWEEN 2 AND 5),
 IsOverride bit NOT NULL, Comment nvarchar(500) NULL, UpdatedByUserId int NOT NULL REFERENCES Users,
 UpdatedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME(),
 FOREIGN KEY(TermId,AcademicYearId) REFERENCES Terms(Id,AcademicYearId),
 CHECK((IsAnnual=1 AND TermId IS NULL) OR (IsAnnual=0 AND TermId IS NOT NULL)),
 UNIQUE(StudentId,SubjectId,AcademicYearId,TermId)
);
CREATE TABLE AuditLog(
 Id bigint IDENTITY PRIMARY KEY, UserId int NOT NULL REFERENCES Users, Action nvarchar(20) NOT NULL,
 EntityName nvarchar(40) NOT NULL, EntityId int NOT NULL, [Timestamp] datetime2 NOT NULL DEFAULT SYSUTCDATETIME(),
 Details nvarchar(1000) NULL
);
CREATE TABLE Sessions(
 TokenHash binary(32) PRIMARY KEY, UserId int NOT NULL REFERENCES Users, ExpiresAt datetime2 NOT NULL
);
CREATE INDEX IX_Sessions_User ON Sessions(UserId);
COMMIT;
GO
CREATE OR ALTER VIEW vStudentSchedule AS
SELECT st.Id StudentId, sc.Id ScheduleId, d.Id LessonDateId, d.[Date], d.Topic, d.IsCancelled, sc.LessonNumber,
       sc.StartTime, sc.EndTime, sc.Room, su.Name Subject, su.Id SubjectId,
       CONCAT(u.LastName,N' ',u.FirstName,COALESCE(N' '+u.MiddleName,N'')) Teacher
FROM Students st JOIN Schedule sc ON sc.ClassId=st.ClassId JOIN LessonDates d ON d.ScheduleId=sc.Id
JOIN Teachers t ON t.Id=sc.TeacherId JOIN Users u ON u.Id=t.UserId JOIN Subjects su ON su.Id=sc.SubjectId;
GO
CREATE OR ALTER VIEW vCurrentGrades AS
SELECT g.Id,g.StudentId,g.Value,g.Comment,g.CreatedAt,g.UpdatedAt,s.SubjectId,s.Subject,s.[Date],s.Teacher,
       CONCAT(u.LastName,N' ',u.FirstName,COALESCE(N' '+u.MiddleName,N'')) Student, d.LessonNumber
FROM Grades g JOIN vStudentSchedule s ON s.LessonDateId=g.LessonDateId AND s.StudentId=g.StudentId
JOIN Students st ON st.Id=g.StudentId JOIN Users u ON u.Id=st.UserId JOIN Schedule d ON d.Id=s.ScheduleId;
GO
CREATE OR ALTER VIEW vFinalGrades AS
SELECT f.*,s.Name Subject,t.Name Term
FROM FinalGrades f JOIN Subjects s ON s.Id=f.SubjectId LEFT JOIN Terms t ON t.Id=f.TermId;
GO
CREATE OR ALTER VIEW vTeacherClasses AS
SELECT a.Id,a.TeacherId,t.UserId,a.AcademicYearId,a.ClassId,c.Name ClassName,a.SubjectId,s.Name Subject
FROM TeacherAssignments a JOIN Classes c ON c.Id=a.ClassId JOIN Subjects s ON s.Id=a.SubjectId
JOIN Teachers t ON t.Id=a.TeacherId;
GO
CREATE OR ALTER PROCEDURE SeedLessonDates @scheduleId int AS
BEGIN
 SET NOCOUNT ON;
 DECLARE @day int, @start date, @end date;
 SELECT @day=s.DayOfWeek,@start=y.StartDate,@end=y.EndDate
 FROM Schedule s JOIN AcademicYears y ON y.Id=s.AcademicYearId WHERE s.Id=@scheduleId;
 IF @day IS NULL RETURN;
 DECLARE @date date=DATEADD(day,(@day-1-DATEDIFF(day,'19000101',@start)%7+7)%7,@start);
 WHILE @date<=@end
 BEGIN
  IF NOT EXISTS(SELECT 1 FROM LessonDates WHERE ScheduleId=@scheduleId AND [Date]=@date)
   INSERT LessonDates(ScheduleId,[Date]) VALUES(@scheduleId,@date);
  IF DATEDIFF(day,@date,@end)<7 BREAK;
  SET @date=DATEADD(day,7,@date);
 END;
END;
GO

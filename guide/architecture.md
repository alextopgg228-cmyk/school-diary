# Архитектура

```mermaid
flowchart LR
  B["Браузер · JS"] -->|JSON по HTTPS| A["ASP.NET Core · REST API"]
  W["Windows · WPF / .NET Framework 4.8"] -->|JSON по HTTPS| A
  A -->|Параметризованные команды SqlClient| S["Microsoft SQL Server · SchoolDiaryDB"]
  G["GitHub Pages"] --> D["Публичный JavaScript-демо"]
```

В режиме живых данных один API обслуживает сайт и WPF. API проверяет роль по сеансу и проверяет связь пользователя с запрошенными данными. Ученик связан со своей записью в таблице учеников, родитель с детьми через таблицу связей, учитель с предметами и классами через назначения. Администратор управляет справочниками. Изменения становятся видны при новом запросе с сайта или из WPF.

Пароль хэшируется PBKDF2-SHA256 с индивидуальной случайной солью и 600 000 итераций. В БД хранится SHA-256-хэш случайного токена сеанса. Сеанс действует до восьми часов и отзывается при выходе, отключении учётной записи или смене пароля. SQL-запросы используют параметры. Связанные изменения и записи аудита выполняются в одной транзакции. Операции записи сериализуются блокировкой приложения SQL Server, чтобы проверка пересечений учитывала ранее сохранённую операцию.

## Данные

```mermaid
erDiagram
  ROLES ||--o{ USERS : роль
  USERS ||--o| STUDENTS : профиль
  USERS ||--o| TEACHERS : профиль
  USERS ||--o{ PARENT_STUDENT : родитель
  STUDENTS ||--o{ PARENT_STUDENT : ребёнок
  ACADEMIC_YEARS ||--o{ TERMS : четверти
  ACADEMIC_YEARS ||--o{ CLASSES : классы
  CLASSES ||--o{ STUDENTS : ученики
  CLASSES ||--o{ TEACHER_ASSIGNMENTS : назначения
  TEACHERS ||--o{ TEACHER_ASSIGNMENTS : ведёт
  SUBJECTS ||--o{ TEACHER_ASSIGNMENTS : предмет
  TEACHER_ASSIGNMENTS ||--o{ SCHEDULE : уроки
  SCHEDULE ||--o{ LESSON_DATES : даты
  LESSON_DATES ||--o{ GRADES : текущие
  STUDENTS ||--o{ GRADES : получает
  STUDENTS ||--o{ FINAL_GRADES : получает
  SUBJECTS ||--o{ FINAL_GRADES : предмет
  TERMS o|--o{ FINAL_GRADES : четверть
  USERS ||--o{ SESSIONS : токены
  USERS ||--o{ AUDIT_LOG : действия
```

| Группа | Таблицы и ограничения |
|---|---|
| Учётные записи | `Roles`, `Users`, `Teachers`, `Students`, `ParentStudent`. Логин уникален. Один ученик может быть связан с несколькими родителями. |
| Справочники | `AcademicYears`, `Terms`, `Classes`, `Subjects`, `TeacherAssignments`. Класс и четверть связаны с годом. На один предмет класса есть одно назначение учителя. |
| Расписание | `Schedule` хранит недельное правило, `LessonDates` — уроки на календарные даты. При изменении дня, учителя, предмета или класса даты пересоздаются только для правила без оценок. |
| Журналы | `Grades` хранит одну оценку 2–5 на ученика за урок. `FinalGrades` хранит утверждение по четверти или году, среднее, признак ручного изменения и автора утверждения. |
| Доступ и аудит | `Sessions`, `AuditLog`. Регистрируются успешные входы, изменения оценок, итогов, расписания и справочников. |

Представления `vStudentSchedule`, `vCurrentGrades`, `vFinalGrades` и `vTeacherClasses` определены в скрипте схемы.

Четвертная рекомендация получается округлением среднего по текущим оценкам. Годовая рекомендация получается округлением среднего по уже утверждённым четвертям. Значение ровно на половине округляется вверх. При пустой выборке рекомендации нет, итог вручную выставляется в диапазоне 2–5. Средний балл в таблице сайта считается по текущим оценкам, а итоговые значения в ней появляются после утверждения в WPF.

## API

| Раздел | Маршруты |
|---|---|
| Сеанс | `POST /api/auth/login`, `POST /api/auth/logout`, `GET /api/auth/me` |
| Ученик и родитель | `GET /api/students/my` и `GET /api/students/{id}/schedule`, `/grades/current`, `/grades/final` |
| Рабочее место | `GET /api/teacher/classes`, `/subjects`, `/terms`, `/schedule`, `/gradebook`, `/final-grades` |
| Изменения из WPF | `POST /api/teacher/schedule`, `PUT/DELETE /api/teacher/schedule/{id}`, `POST /api/teacher/grades`, `PUT/DELETE /api/teacher/grades/{id}`, `PUT /api/teacher/final-grades` |
| Администратор | `GET /api/admin/schema`, `/lookups`. CRUD по путям `/api/admin/{kind}` и `/api/admin/{kind}/{id}`, где kind — `users`, `classes`, `subjects`, `years`, `terms`, `assignments`, `links` или `schedule`. |
| Состояние | `GET /api/config`, `GET /api/health`. Проверка состояния выполняет простой запрос к настроенной БД. |

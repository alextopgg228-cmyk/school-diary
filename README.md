# Школьный дневник

Учебный проект для сценариев Центра образования для детей с особыми образовательными потребностями г. Смоленска. В браузере ученик и родитель смотрят расписание и оценки. В WPF учитель ведёт журнал, а администратор управляет классами и учётными записями. Оба клиента получают данные из одного ASP.NET Core API, который подключается к Microsoft SQL Server.

## Открыть сайт

[Комплект для скачивания](https://github.com/alextopgg228-cmyk/school-diary/releases/latest) · [Подключение с другого ПК](guide/remote.md)

[Публичная демонстрация](https://alextopgg228-cmyk.github.io/school-diary/) содержит вымышленные расписание и оценки. В правом верхнем углу можно переключить режим ученика и родителя. В режиме родителя доступен выбор одного из двух детей.

Рабочий сайт запускается вместе с API. По умолчанию локальный адрес — [http://localhost:5090](http://localhost:5090). Для удалённой работы с живыми данными разверните API и SQL Server по инструкции для сетевого стенда.

## Что открыть в редакторах

| Папка или файл | Назначение |
|---|---|
| [docs](docs/) | HTML, CSS и JavaScript сайта. Эту папку можно открыть в VS Code. |
| [SchoolDiary.sln](SchoolDiary.sln) | Решение Visual Studio с приложением WPF и API. Проект WPF можно открыть отдельно через `desktop/SchoolDiary.Desktop.csproj`. |
| [database](database/) | Схема SQL Server и сценарий заполнения. |
| [guide](guide/) | Архитектура, структура БД, руководство и сценарий приёмки. |

## Запуск локального стенда

Понадобятся Windows, .NET SDK 10, .NET Framework 4.8 и запущенный SQL Server 2019 или новее. Для отладки WPF в Visual Studio выберите нагрузку «Разработка классических приложений .NET». Для всего решения используйте Visual Studio с поддержкой .NET 10. У учётной записи, запускающей инициализацию, должны быть права создать БД, а для обычного запуска API достаточно прав чтения и записи в её таблицах и выполнения процедуры `SeedLessonDates`.

Из корня проекта в PowerShell выполните:

```powershell
$env:ConnectionStrings__SchoolDiary = 'Server=.\SQLEXPRESS;Database=SchoolDiaryDB;Integrated Security=True;Encrypt=True;TrustServerCertificate=True'
dotnet run --project server/SchoolDiary.Api.csproj -- --init --seed
.\server\launch-run.ps1
```

Для другого экземпляра SQL Server замените `.\SQLEXPRESS` его адресом. Команда инициализации напечатает сгенерированные пароли учебных учётных записей в консоли. Сохраните их для проверки. При обычном повторном запуске достаточно выполнить `.\server\launch-run.ps1`. При первоначальном наполнении используйте пустую учебную БД.

- На сайте войдите как `student` или `parent` по паролю из консоли.
- В Visual Studio выберите стартовым `SchoolDiary.Desktop`, запустите его, оставьте адрес `http://localhost:5090` и войдите как `teacher` или `admin`. Из PowerShell приложение можно запустить командой `dotnet run --project desktop/SchoolDiary.Desktop.csproj`.
- Официальный сайт школы доступен отдельно. [ОГБОУ «Центр образования для детей с особыми образовательными потребностями г. Смоленска»](https://shkola-darit-nadezhdu.gosuslugi.ru/)

## Документация

- [Архитектура и диаграмма БД](guide/architecture.md)
- [Руководство для ученика, родителя, учителя и администратора](guide/user-guide.md)
- [Сетевое развёртывание API и MSSQL](guide/deploy.md)
- [Отчёт и сценарий приёмки](guide/report.md)

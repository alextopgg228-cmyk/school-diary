# Подключение с другого компьютера

## Другу

1. Скачай `SchoolDiary-WPF.zip` на странице [файлов для скачивания](https://github.com/alextopgg228-cmyk/school-diary/releases/latest) и распакуй архив.
2. Запусти `SchoolDiary.Desktop.exe` на ПК с Windows и .NET Framework 4.8. В поле «Адрес сервера» вставь выданный HTTPS-адрес. Чтобы адрес подставлялся при запуске, сохрани его в `server-url.txt` рядом с приложением.
3. Для WPF используй свой логин учителя или администратора. Для кабинета ученика или родителя открой тот же HTTPS-адрес в браузере и войди под соответствующей учётной записью.

Файл `SchoolDiaryDB.sql` нужен для восстановления учебной базы на другом сервере. При работе с уже опубликованным дневником достаточно браузера, WPF и выданных данных для входа.

## Владельцу хостинга

Требуется отдельный хостинг с ASP.NET Core 10, MSSQL и HTTPS. Сайт и API публикуются вместе. GitHub Pages можно продолжать использовать для публичного демо с вымышленными данными. [Как работает GitHub Pages](https://docs.github.com/en/pages/getting-started-with-github-pages/what-is-github-pages)

Для MonsterASP.NET настройка выглядит так.

1. Создай сайт и базу MSSQL в одном дата-центре. Опубликуй содержимое `SchoolDiary-Hosting.zip` через развёртывание ZIP. [Создать MSSQL](https://help.monsterasp.net/databases/mssql/create-database), [опубликовать ZIP](https://help.monsterasp.net/websites/deploy/zip-file)
2. Из корня репозитория запусти `powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\New-HostedDemo.ps1`. Скрипт создаст `hosted-demo/SchoolDiaryDB-hosted.sql` и `hosted-demo/ACCOUNTS.txt` с индивидуальными учебными паролями. Импортируй SQL в выбранную пустую базу. [Импорт SQL](https://help.monsterasp.net/databases/mssql/import-sql-file)
3. Подключи API к базе через переменную окружения `ConnectionStrings__SchoolDiary` в панели хостинга. Используй строку подключения провайдера с шифрованием. Включи HTTPS и перенаправление HTTP на HTTPS для сайта и перезапусти приложение. [Переменные окружения](https://help.monsterasp.net/websites/configuration/environment-variables), [HTTPS](https://help.monsterasp.net/domains-https/https/lets-encrypt)
4. Открой `/api/health` на HTTPS-адресе. Ответ `{"ready":1}` подтверждает подключение к MSSQL. Войди на сайт как `student`, в WPF как `teacher`. Передай другу HTTPS-адрес, ссылку на архив WPF и его учебные логины лично.

На бесплатном тарифе приложение может запускаться после простоя, а HTTPS активирует поддержка. Неактивные сервисы могут быть переведены в архив. [Условия бесплатного тарифа](https://help.monsterasp.net/getting-started/first-steps/free-vs-premium)

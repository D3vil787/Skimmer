# Skimmer · История изменений / Changelog

## 0.8.0

**Русский**

- Skimmer перешёл на .NET 10 LTS. Для Windows x64 по-прежнему достаточно одного `Skimmer.exe`. Отдельная установка .NET не требуется. Форматы кэша и настроек сохранены.
- Добавлены шесть тестов: фильтрация файлов, переименование и удаление при повторном чтении папки, отмена сканирования, актуальность превью, восстановление после неполной записи индекса и обрыва файла данных.
- Перед выпуском GitHub Actions запускает собранный EXE на тестовом изображении, проверяет создание превью и закрытие приложения. Отчёт о тестах доступен в артефактах сборки.
- Обновлены страницы проекта на русском и английском языках: прямая ссылка на скачивание и снимки обеих тем.

**English**

- Skimmer now runs on .NET 10 LTS. Windows x64 users still need only `Skimmer.exe`. No separate runtime installation is required. Existing settings and cache formats are unchanged.
- Six new tests cover file filtering, rescanning after renames and deletions, cancellation, cache freshness, incomplete index writes and truncated thumbnail data.
- Before release, GitHub Actions launches the standalone EXE with a sample image, checks thumbnail generation and closes the app. Test reports are available as build artifacts.
- Both READMEs now include a direct download link and screenshots of both themes.

[Earlier releases / Предыдущие версии](https://github.com/D3vil787/Skimmer/releases)

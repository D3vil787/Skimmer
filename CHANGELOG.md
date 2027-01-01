# Skimmer · История изменений / Changelog

## Русский

### 0.8.1

- При сбое создания миниатюры Skimmer повторяет попытку. Временные ошибки больше не сохраняются в кэше.
- Исправлены просмотр в масштабе 100% при быстром листании и освобождение изображений при закрытии.
- После сбоя наблюдения Skimmer повторно подключается к папке и проверяет её содержимое.
- В окне обновления можно пролистать историю всех версий до 0.1.0. Сначала идут самые свежие изменения.
- Начиная с 0.8.1 окно показывает историю на языке интерфейса, отмечает установленную версию и больше не обрезает текст после 4 000 символов.

### 0.8.0

- Переход на .NET 10 LTS. Сохранены один автономный EXE, настройки и кэш.
- Добавлены шесть тестов для папок и кэша. Перед выпуском проверяется запуск EXE и создание превью.
- На GitHub появились снимки обеих тем и прямая ссылка на скачивание.

### 0.7.5

Ctrl + колесо мыши меняет размер миниатюр.

### 0.7.4

Фотографии можно выделять рамкой.

### 0.7.3

На небольших экранах настройки прокручиваются, а кнопки «ОК» и «Отмена» остаются на виду.

### 0.7.2

Правый клик по пустому месту в сетке открывает меню папки Проводника.

### 0.7.1

Исправлена читаемость уведомления об обновлении в тёмной теме.

### 0.7.0

Добавлено контекстное меню Проводника для фотографий и папок.

### 0.6.1

При безвозвратном удалении требуется подтверждение. По умолчанию выбрано «Нет».

### 0.6.0

Интерфейс приведён к единому стилю UiKit.

### 0.5.0

Сетка автоматически обновляется при изменении содержимого папки.

### 0.4.0

Добавлен выбор темы: светлая, тёмная или как в Windows.

### 0.3.0

В адресной строке можно переходить по частям пути и выбирать подпапки.

### 0.2.4

Сохраняется ширина дерева папок, которую пользователь задал вручную.

### 0.2.3

Skimmer запоминает ширину дерева папок с учётом масштаба экрана.

### 0.2.2

Исправлено открытие последней папки при запуске.

### 0.2.1

Для скачивания оставлен один автономный EXE.

### 0.2.0

Добавлены обновления через GitHub, плитки подпапок, выделение и удаление нескольких файлов, запоминание последней папки.

### 0.1.0

Первый выпуск: дерево папок, сетка миниатюр, дисковый кэш и полноэкранный просмотр.

## English

### 0.8.1

- Failed thumbnails are retried. Temporary errors no longer persist in the cache.
- Fixed 100% zoom while paging and disposal of images after closing the viewer.
- Skimmer reconnects and rescans after folder notifications fail.
- Scroll through every release back to 0.1.0 in the update dialog, newest first.
- Starting with 0.8.1, the dialog uses the interface language, marks the installed version and displays more than 4,000 characters.

### 0.8.0

- Moved to .NET 10 LTS, keeping the standalone EXE, settings and cache.
- Added six folder and cache tests. Releases now require startup and thumbnail checks.
- Added screenshots and a direct download link to GitHub.

### 0.7.5

Ctrl + mouse wheel resizes thumbnails.

### 0.7.4

Drag a rectangle to select photos.

### 0.7.3

Settings scroll on short screens while OK and Cancel stay visible.

### 0.7.2

Right-click empty grid space for the Explorer folder menu.

### 0.7.1

Improved update banner contrast in dark mode.

### 0.7.0

Added Explorer context menus for photos and folders.

### 0.6.1

Permanent deletion requires confirmation with No selected by default.

### 0.6.0

Updated the interface to follow UiKit.

### 0.5.0

The grid refreshes automatically when folder contents change.

### 0.4.0

Choose light, dark or system theme.

### 0.3.0

Navigate using the clickable breadcrumb bar and subfolder menus.

### 0.2.4

Preserve the folder tree width set by dragging the divider.

### 0.2.3

Remember folder tree width across display scales.

### 0.2.2

Fixed reopening the last folder at startup.

### 0.2.1

Downloads now include a single self-contained EXE.

### 0.2.0

Added GitHub updates, folder tiles, multiple selection, deletion and last-folder memory.

### 0.1.0

First release: folder tree, thumbnail grid, disk cache and full-screen viewing.

# Skimmer · История изменений / Changelog

## Русский

### 0.13.0

- При удержании Delete или Shift+Delete программа игнорирует автоповтор клавиши. При отмене удаления курсор остаётся на выбранном снимке.
- Если кэш занят другим экземпляром Skimmer, фотографии можно просматривать без одновременной записи в кэш. Временная блокировка индекса больше не приводит к сбросу превью.
- При ошибке чтения открытой папки Skimmer сохраняет текущий список до повторной проверки. Завершение фоновой обработки учитывает задержки при чтении файлов.
- Настройки сохраняются через временный файл. Параллельные загрузки обновлений используют отдельные файлы.

### 0.12.2

- Исправлено положение окна настроек. После расчёта высоты окно центрируется в пределах рабочей области монитора. Заголовок и кнопки «ОК» и «Отмена» остаются на экране, длинный список настроек прокручивается.

### 0.12.1

- Фоновая индексация и подготовка архива объединены в «Настройки → Индексация фотографий». Для каждой папки можно выбрать режим «Постоянно» или «Однократно».
- «Запустить» и «Остановить» работают в обоих режимах. Настройка вложенных папок общая. Старое расписание сохраняется.

### 0.12.0

- Управление кэшем: число превью, размер и последнее использование каждой папки. Можно очистить выбранные папки или весь кэш и отдельно удалить устаревшие превью.
- Лимит размера проверяется после индексации и освобождения папок. Первыми удаляются самые старые неиспользуемые кэши.
- «Подготовить архив…» создаёт превью в фоне для выбранной папки и подпапок. Есть счётчики и остановка. Содержимое папок в сетке остаётся раздельным.
- Оптимизировано открытие больших папок. Проведена проверка на 200 000 тестовых JPEG.

### 0.11.3

- В полноэкранном просмотре при равномерной прокрутке с Ctrl масштаб меняется непрерывно. При смене направления зум сразу следует за колесом от текущего масштаба.
- Для более точного приближения один щелчок колеса увеличивает масштаб на 12% вместо 20%. Анимация быстрого просмотра по пробелу осталась прежней.

### 0.11.2

- Зум и быстрый просмотр по пробелу используют аппаратное ускорение Direct2D и синхронизируются с обновлением экрана через Windows. Это уменьшает рывки, особенно на больших экранах с высокой частотой обновления.
- Если аппаратное ускорение недоступно, просмотрщик автоматически использует программную отрисовку.

### 0.11.1

- Ctrl + колесо плавно меняет масштаб под курсором без остановки на 100%. Клавиша Z и средняя кнопка мыши плавно переключают между 100% и вписыванием в экран.
- По пробелу фотография разворачивается из миниатюры и сворачивается обратно при отпускании. Направление можно изменить прямо во время перехода.

### 0.11.0

- При возврате в папку восстанавливаются фотография и прокрутка. Отдельно можно включить запоминание сортировки и размера превью для каждой папки.
- Ctrl+G — переход по времени из имени файла или по номеру. При прокрутке ползунком видны время и номер кадра. F3 — поиск по имени.
- Удерживайте пробел в сетке для быстрого просмотра. Tab скрывает дерево папок, F11 разворачивает сетку. В просмотрщике Ctrl + колесо меняет масштаб под курсором.
- Добавлены переименование, инверсия выделения, копирование, вырезание, вставка и копирование путей. В настройках можно назначить две папки архива для перемещения клавишами M и Shift+M.

### 0.10.0

- Новые снимки доступны для листания в полноэкранном режиме. При обновлении сохраняются текущий кадр, масштаб и положение увеличенной фотографии.
- Сетка сохраняет выделение и вертикальное положение видимой фотографии. Перестроение откладывается на время выделения рамкой и перетаскивания ползунка.
- В настройках можно добавлять новые снимки в конец списка и включить счётчик поступлений. По умолчанию сохраняется выбранная сортировка, счётчик скрыт.
- Перед удалением Skimmer проверяет размер и время изменения файла.

### 0.9.0

- При небольших изменениях Skimmer читает сведения только о затронутых фотографиях. При массовых изменениях и сбоях наблюдения папка проверяется целиком.
- При быстром листании текущий кадр получает приоритет. Во время полноэкранного просмотра фоновая индексация приостанавливается.
- Добавлены тесты обновления списка при всех режимах сортировки и стенд для замеров на больших папках.

### 0.8.1

История версий на языке интерфейса с отметкой установленной версии. Повторные попытки создания превью, восстановление наблюдения за папкой, исправления масштаба 100% и освобождения памяти.

### 0.8.0

Переход на .NET 10 LTS. Добавлены тесты папок, кэша и запуска EXE, обновлены страницы проекта.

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

### 0.13.0

- Holding Delete or Shift+Delete no longer repeats the command. Cancelling deletion keeps the selected photo in focus.
- If another Skimmer instance owns the cache, browsing continues without concurrent writes. A temporarily locked index no longer resets thumbnails.
- When a folder refresh fails, the current list stays visible until a retry. Background shutdown accounts for delayed file reads.
- Settings are replaced via a temporary file. Concurrent update downloads use separate files.

### 0.12.2

- Settings now centers within the monitor's work area after sizing. The title bar, OK and Cancel stay on screen while long settings lists scroll.

### 0.12.1

- Background indexing and archive preparation now share one list in Settings → Photo indexing. Choose Recurring or One-time for each folder.
- Start and Stop work in both modes and share the Include subfolders setting. Existing schedules are preserved.

### 0.12.0

- Manage cache shows thumbnail counts, sizes and last use per folder. Clear selected folders, clear everything or remove stale thumbnails separately.
- Size limits are rechecked after indexing and folder release. The oldest unused folder caches are removed first.
- Prepare archive builds thumbnails once in the background for a folder and its subfolders, with progress and cancellation. Folders stay separate in the grid.
- Optimized large folder opening and tested with 200,000 synthetic JPEG files.

### 0.11.3

- Steady Ctrl+wheel input now produces continuous zoom in the full-screen viewer. Reversing the wheel cancels pending motion and starts from the visible scale.
- Each wheel notch zooms in by 12% instead of 20% for finer control. The Space preview animation is unchanged.

### 0.11.2

- Zoom and Space previews use Direct2D hardware acceleration and follow the Windows compositor's refresh cycle to reduce stutter, especially on high-resolution, high-refresh displays.
- The viewer falls back to software rendering when hardware acceleration is unavailable.

### 0.11.1

- Ctrl + wheel zooms smoothly at the pointer without stopping at 100%. Z and middle click animate between actual size and fit to screen.
- Hold Space to expand a thumbnail and release to collapse it. Press or release again mid-transition to reverse direction.

### 0.11.0

- Resume the current photo and scroll position per folder. Optionally remember each folder's sort order and thumbnail size.
- Ctrl+G jumps to a filename timestamp or photo number. Drag the scrollbar for the time and position. F3 searches names.
- Hold Space in the grid for a quick preview. Tab hides the tree, F11 expands the grid, and Ctrl+wheel zooms at the pointer in the viewer.
- Rename, invert selection, copy, cut, paste and copy paths. Assign two archive folders in Settings to move photos with M or Shift+M.

### 0.10.0

- New photos are available in full-screen view without losing the current frame, zoom or pan position.
- Grid updates retain selection and the vertical position of a visible photo. Refresh waits for selection and scrollbar drags to finish.
- Optional append mode and new photo counter. Existing sorting remains the default and the counter starts hidden.
- Skimmer checks file size and modification time before deletion.

### 0.9.0

- Small updates read metadata only for changed photos. Large batches and watcher failures trigger a full rescan.
- The current photo takes priority when paging quickly. Background indexing pauses during full-screen viewing.
- Added tests for every sort mode and a benchmark for large folders.

### 0.8.1

Localized release history with installed version marker, thumbnail retries, watcher recovery, 100% zoom and memory fixes.

### 0.8.0

Moved to .NET 10 LTS. Added folder, cache and startup tests and updated project pages.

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

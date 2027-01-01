# Skimmer 0.9.0 · Проверка больших папок / Large folder benchmark

Windows x64, .NET 10, PowerShell, из корня проекта / from the repository root:

```powershell
dotnet build tests/Skimmer.Bench -c Release
foreach ($n in 1000,10000,50000) {
    ./tests/Skimmer.Bench/bin/Release/net10.0-windows/Skimmer.Bench.exe $n
}
```

Each process writes separate copies of one synthetic 640 × 480 JPEG into a fresh temporary directory. The first open starts with an empty Skimmer cache; the second reopens the disk cache. Windows file caches are left intact. The benchmark times the folder engine, excluding application startup, watcher delay and painting. It deletes its own test files on completion.

Слева — 0.8.1, справа — 0.9.0. Единицы — мс, кроме памяти. Один локальный прогон на версию и размер. Для обновления приведена медиана семи добавлений по одному файлу. В 0.8.1 использовался полный вызов `FolderSession.Open`, в 0.9.0 — `Refresh` с путём нового файла. Остальные колонки показывают время от начала открытия до готовности соответствующего результата.

| JPEG | Список, пустой кэш / coldList | 40 превью / cold screen | Весь кэш / index | Список повторно / warmList | 40 превью / warm screen | Один файл / refreshMedian | Пик процесса / peakMiB |
|---:|---:|---:|---:|---:|---:|---:|---:|
| 1 000 | 17 → 13 | 242 → 124 | 1088 → 922 | 25 → 12 | 46 → 29 | 1.70 → 0.21 | 63 → 65 |
| 10 000 | 36 → 32 | 157 → 149 | 9713 → 9935 | 56 → 51 | 75 → 74 | 18.44 → 0.84 | 93 → 80 |
| 50 000 | 129 → 138 | 264 → 253 | 39047 → 38026 | 256 → 217 | 277 → 229 | 139.39 → 3.23 | 145 → 132 |

Память — пиковый рабочий набор процесса стенда. Фотографии с камеры, сетевые диски, полноэкранный просмотр и затраты на отрисовку здесь не измерялись. Небольшие отличия между одиночными прогонами могут быть вызваны нагрузкой на компьютер.

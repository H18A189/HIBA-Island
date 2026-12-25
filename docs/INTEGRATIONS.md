# Источники и ограничения

## Проверено в V0.1

Локальные часы и дата читаются из DateTime.Now, формат даты — ru-RU. Проверены отображение, обновление интерфейса, перенос окна по данным Screen и GetDpiForWindow, пробное полноэкранное окно, JSON и очередь демонстрационных событий. Результаты проверок оболочки приведены в [журнале](../CHANGELOG.md). Системное размытие на данной версии Windows недоступно по [требованиям DWM](https://learn.microsoft.com/en-us/windows/win32/api/dwmapi/ne-dwmapi-dwm_systembackdrop_type).

## V0.2 System

| Модуль | Реализованный источник | Проверка и ограничения |
| --- | --- | --- |
| Система | [GetSystemTimes](https://learn.microsoft.com/en-us/windows/win32/api/processthreadsapi/nf-processthreadsapi-getsystemtimes), [GlobalMemoryStatusEx](https://learn.microsoft.com/en-us/windows/win32/api/sysinfoapi/nf-sysinfoapi-globalmemorystatusex), [PDH](https://learn.microsoft.com/en-us/windows/win32/api/pdh/nf-pdh-pdhgetformattedcounterarrayw), DriveInfo | Ryzen 7 2700, RX 5600 XT и три фиксированных тома. Дельты CPU учитывают idle внутри kernel. Суммируются процессы одного движка GPU и показывается самый загруженный [движок](https://devblogs.microsoft.com/directx/gpus-in-the-task-manager/). Первой паре отсчётов нужно время |
| Температуры | Документированный устаревающий [ADL2_New_QueryPMLogData_Get](https://gpuopen-librariesandsdks.github.io/adl/group__OVERDRIVE8API.html) и [ADL_PMLOG_TEMPERATURE_EDGE](https://github.com/GPUOpen-LibrariesAndSDKs/display-library/blob/master/include/adl_defines.h) | Драйвер AMD 32.0.21045.35002, atiadlxx.dll из System32, 37–38 °C при проверке. Только чтение. В Win32_TemperatureProbe нет температуры CPU, поставщик LibreHardwareMonitor не обнаружен. Драйверы не устанавливались |
| Звук | [Core Audio endpoints](https://learn.microsoft.com/en-us/windows/win32/coreaudio/endpoint-volume-controls), [аудиосеансы](https://learn.microsoft.com/en-us/windows/win32/coreaudio/audio-sessions), [NAudio.Wasapi 2.2.1](https://www.nuget.org/packages/NAudio.Wasapi/2.2.1) | При проверке Windows сообщила выход G325 LIGHTSPEED, доступный микрофон и девять сеансов. Контролируется выбранное Windows мультимедийное устройство. Перед записью повторно сверяются ID устройства и сеанса. Отдельная интеграция G435 остаётся на V0.4 |
| Интернет | [IPInterfaceStatistics](https://learn.microsoft.com/en-us/dotnet/api/system.net.networkinformation.ipinterfacestatistics), [Network List Manager](https://learn.microsoft.com/en-us/windows/win32/api/netlistmgr/nf-netlistmgr-inetworklistmanager-getconnectivity), [Ping](https://learn.microsoft.com/en-us/dotnet/api/system.net.networkinformation.ping) | Дельта байтов на выбранном адаптере делится на время Stopwatch. Состояние интернета по Windows и ICMP относятся к маршрутизации ОС в целом. Проверены локальный IPv4, обе скорости и 127.0.0.1. По отдельному нажатию возможен HTTPS-запрос к [ipify](https://www.ipify.org/). Внешние проверки не выполнялись |
| Питание | [Поддержка сна](https://learn.microsoft.com/en-us/windows/win32/api/powrprof/nf-powrprof-ispwrsuspendallowed), [SetSuspendState](https://learn.microsoft.com/en-us/dotnet/api/system.windows.forms.application.setsuspendstate), [shutdown.exe](https://learn.microsoft.com/en-us/windows-server/administration/windows-commands/shutdown) | Сон поддерживается. Таймер локальный, без принудительного закрытия приложений. При наступлении срока используется /s или /r вместе с /t 0. Все действия требуют подтверждения. Проверены отмена и однократное исполнение на тестовом адаптере |
| Заметки | [System.Text.Json](https://learn.microsoft.com/en-us/dotnet/standard/serialization/system-text-json/how-to) и замена файла через временный | Проверены клавиатура, создание, правка, поиск, закрепление, восстановление из локального файла и черновика |
| Буфер обмена | [AddClipboardFormatListener](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-addclipboardformatlistener), [форматы Windows](https://learn.microsoft.com/en-us/windows/desktop/dataxchg/clipboard-formats), [DPAPI](https://learn.microsoft.com/en-us/windows/win32/api/dpapi/nf-dpapi-cryptprotectdata) | По умолчанию слушателя нет. После согласия только новые CF_UNICODETEXT до 16 384 символов. Пропускаются неизвестные и исключённые владельцы, свои копии, ExcludeClipboardContentFromMonitorProcessing и запрет CanIncludeInClipboardHistory. Тестировали синтетические записи и приватный режим без сбора реального буфера |

## V0.3.1 Music

Источник — [Windows GSMTC](https://learn.microsoft.com/en-us/uwp/api/windows.media.control.globalsystemmediatransportcontrolssessionmanager). [Сессия](https://learn.microsoft.com/en-us/uwp/api/windows.media.control.globalsystemmediatransportcontrolssession) предоставляет свойства трека, Thumbnail, PlaybackInfo и TimelineProperties. Подход с отдельной обработкой метаданных, обложки и временной шкалы сопоставим с [Wallpaper Engine](https://docs.wallpaperengine.io/en/web/audio/media.html).

В Windows 10 22H2 проверена одна сессия настольного клиента 5.128.0.0. На паузе доступны название, исполнитель, картинка, позиция, длительность и флаги команд. Реальные действия и смена композиции не инициировались. Запущенный Яндекс Браузер не опубликовал активную сессию. SourceAppUserModelId браузера не доказывает источник сайта. При отсутствии явного признака Яндекс Музыки доступен ручной выбор сессии. Клиент обнаруживается по процессу, запуск проверяет стандартный путь установки в LocalAppData.

[Справка Яндекс Музыки](https://yandex.ru/support/music/ru/listening-and-settings/player-functions) описывает «Текстомузыку» в самом плеере. Официальный интерфейс экспорта синхронизированных строк для стороннего приложения не подтверждён. В V0.3.1 использовались LRC по выбору пользователя. Нет доступа к аккаунту, токенам, браузерным профилям и сторонним базам текстов.

## V0.3.2 Music Glow & Dynamic Notch

При повторной проверке во время воспроизведения Яндекс Музыки Windows предоставила измеритель активной сессии. После закрытия панели и истечения задержки Idle островок сохранил форму капсулы.

На проверенной Windows 10 22H2 (19045) [WASAPI Process Loopback](https://learn.microsoft.com/en-us/samples/microsoft/windows-classic-samples/applicationloopbackaudio-sample/) недоступен. Microsoft указывает минимальную сборку 20348. [Обычный loopback](https://learn.microsoft.com/en-us/windows/win32/coreaudio/loopback-recording) включает другие звуки устройства, поэтому приложение его не записывает.

Используется [измеритель пиков Core Audio](https://learn.microsoft.com/en-us/windows/win32/coreaudio/peak-meters) активной сессии на основном мультимедийном выходе. Сопоставление по имени процесса и идентификатору GSMTC приблизительное. Полоски показывают историю уровня, без частотного анализа. При отсутствии совпадения или для распространённых браузеров используется резервное движение. Вкладки нельзя надёжно разделить по имени процесса. Частота обновления до 20 Гц в брови, около 11 Гц для раскрытой обводки. После затухания таймер кадров останавливается. При скрытии окна подписки GSMTC снимаются.

В настольном клиенте на паузе доступны реальные метаданные, но активного измерителя и медиасессии браузера при проверке не было. [Свойства GSMTC](https://learn.microsoft.com/en-us/uwp/api/windows.media.control.globalsystemmediatransportcontrolssessionmediaproperties) не содержат текста песни. В UI Automation плеера, меню и карточки проверенного трека доступны сведения о треке и позиция плеера, без идентифицируемых строк песни и их меток. Это наблюдение относится к текущему треку. Фоновое чтение интерфейса клиента не используется. При смене композиции проверяются только пользовательские файлы в папке Lyrics приложения. Настройка описана в [README](../README.md).

Распознавание панели вкладок основано на классе активного окна Chromium, Firefox или ApplicationFrameWindow и пересечении с бровью в экранных координатах. Некоторые приложения Electron имеют тот же класс. При включённом Idle в этой области для раскрытия сначала задержите указатель у края. Источник часового прогноза ещё не подключён.

## Автоматический текст песен

Штатный плеер Яндекс Музыки показывает текст внутри приложения. В проверенной версии не найден документированный интерфейс выдачи строк и времени внешнему приложению. В доступных элементах текущего плеера видны общая позиция и длительность. HIBA не читает закрытые хранилища клиента.

Для выбранной медиасессии сначала проверяются локальные файлы. При отсутствии текста [открытый API LRCLIB](https://lrclib.net/docs) получает метаданные по HTTPS. При наличии четырёх полей вызывается `/api/get`. Если точной записи нет или альбом пуст, используется `/api/search` по исполнителю и названию. Для результатов проверяются нормализованные исполнитель и название, допуск по округлённой длительности составляет 2 секунды. Совпадению альбома отдаётся приоритет. При неизвестной длительности требуется совпадение альбома. Если нет обоих полей, запрос пропускается. Совпадение метаданных не гарантирует идентичный мастеринг или точность разметки.

Кэш содержит до 24 ответов в памяти процесса на 30 минут. При Cache-Control no-store, no-cache или явном max-age ответ в этот кэш не попадает. Сохранение полученных текстов на диск отсутствует. Отключение модуля очищает кэш. Новый трек или ручной импорт отменяет незавершённый запрос. При сетевой ошибке повтор возможен через минуту. Текст без меток показывается без подсветки.

На Windows 10 22H2 проверен автоматический переход в настольной Яндекс Музыке с DEAD BLONDE — «Пионерка» (LRCLIB 8868012, 39 строк) на Satyr — «Сергей Шнуров (Пародия)» (41220334, 27 строк). Проверены очистка старых строк, показ полученного текста в расширенном блоке до импорта, удержание строки на паузе и перемотка. Отдельно проверены запросы к каталогу и повторные чтения из кэша для XXL, Hello и Yellow.

Проверка `HibaIsland.Checks --lyrics` читает реальную сессию и выводит только метаданные, номер записи, счётчик строк и индекс. Добавьте `--browser` для браузера, `--watch` для ожидания следующего трека или `--catalog` для прямой проверки каталога. Флаг `--transport` временно ставит активное воспроизведение на паузу, перематывает и возвращает прежнюю позицию. Используйте его только при согласии на управление плеером.

В настольном клиенте также проверена Adele — Hello. Сессия передала длительность 295,5 секунды без альбома. Получена запись 7440659, в расширенном блоке до ручного импорта проверено присутствие строк из ответа с 51 меткой. Для трека без альбома источник может отличаться от результата запроса по всем четырём полям.

Отдельная проверка `--lyrics --browser` не обнаружила сессии браузера в GSMTC во время повторных замеров. Загрузка через браузер требует отдельной проверки на опубликованной медиасессии. Если Windows сообщает только имя браузера, выберите его вручную в списке плееров HIBA.

## Следующие этапы

Предварительные направления по ТЗ. Перед реализацией требуется отдельная проверка каждого интерфейса и минимальное чтение без изменений.

| Этап | Модуль | Сейчас | Проверить на этапе модуля |
| --- | --- | --- | --- |
| 0.3 | Погода | Демо | Условия [Open-Meteo](https://open-meteo.com/en/docs), Симферополь, Europe/Moscow, кеш и время обновления |
| 0.3 | Яндекс | Запланирован | [Поиск в браузере](https://yandex.ru/search/) с кодированием запроса |
| 0.3 | Календарь | Запланирован | Локальные события и ICS, позднее отдельный OAuth |
| 0.3 | ChatGPT | Демо | Запуск клиента или сайта и локальный черновик. API только по отдельному согласию |
| 0.4 | Happ VPN | Демо | [Официальный клиент](https://github.com/HappDev/happ_su), подтверждённый статус и доступные команды |
| 0.4 | Telegram | Демо | Запуск клиента, затем [TDLib](https://core.telegram.org/tdlib/) с согласованной авторизацией |
| 0.4 | Steam | Демособытие | [Steamworks](https://partner.steamgames.com/doc), URI и подтверждённые локальные данные |
| 0.4 | Загрузки | Запланирован | Отдельные адаптеры. [Расширение браузера](https://developer.chrome.com/docs/extensions/reference/api/downloads) только по согласию |
| 0.4 | Logitech G435 | Подпись в демо звука | [G HUB](https://support.logi.com/) или Windows. Процент только при доступном источнике |
| 0.4 | HIBA NetFlow | Демо | Предыдущих исходников в проекте нет. Дождаться отдельного предоставления и проверить штатное чтение статистики MR90X V1 без изменения роутера |

Аккаунты и сообщения сторонних приложений не подключены. Заметки и история текста не отправляются в сеть.


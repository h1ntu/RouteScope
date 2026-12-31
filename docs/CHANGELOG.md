# RouteScope 3.3.2

- Шапка главного окна стала компактнее: таблица рейтинга вмещает больше строк, а в левой карточке открыт график RTT.
- Кнопки текущей серии («Отчёт» и «CSV») перенесены в заголовок таблицы рейтинга; в шапке оставлены «Наблюдение», «История» и настройки.
- Предупреждение о повышенном джиттере выделено янтарным акцентом, под статус-строки добавлены полупрозрачные подложки, а блок сравнения с прошлым замером стал компактнее. Кнопка «К лидеру» скрывается, когда лидер уже выбран.
- Compact main header: the ranking table fits more rows and the left card shows the RTT chart.
- Moved per-run Report and CSV buttons into the ranking header; kept Monitor, History and Settings in the top bar.
- Highlighted the series jitter warning in amber, added dark backdrops behind status lines, compacted the previous-run comparison and hid "Best node" when the leader is already selected.

# RouteScope 3.3.1

- При обновлении компонента запуска на новую версию RouteScope полностью удаляет прежнюю запись IFEO (включая пустой подраздел реестра) и старый файл компонента, проверяет очистку, устанавливает новую версию и повторно проверяет регистрацию и контрольную сумму.
- Строка состояния маршрута на главном экране теперь различает актуальный компонент и состояние «требуется переустановка»; кнопка в разделе «Маршрут» в этом случае предлагает «Переустановить компонент».
- On launch-component upgrades, RouteScope fully removes the previous IFEO registration (including an empty registry subkey) and binary, verifies cleanup, installs the new version and re-verifies the installed component.
- The main route status line now distinguishes an outdated component ("reinstall required") from an up-to-date install, and the Route action button switches to "Reinstall component".

# RouteScope 3.3.0

- Для ручного туннеля доступно наблюдение в трее с контрольным узлом. Звук предупреждений включается в настройках. Кнопка наблюдения показывает текущее состояние.
- Таблица и история используют средний джиттер. Уведомление «Типичный шаг RTT» показывает медиану абсолютных изменений соседних проб. Для игрового TCP журнал подключения поясняет, что сетевой замер выполнен по UDP.
- В рейтинге таблицы вес джиттера равен 1,25, коэффициент доли неудач — 240. Полная формула приведена в [README](../README.md) и в HTML-отчёте.

# RouteScope 3.2.7

- Проверка подключения показывает имя и адрес туннеля, если игра записала выбор Override. Подтверждение установленного соединения отображается отдельно.
- В автовыборе видны список кандидатов, источник замера и исключённые группы. MSK2 и MSK2X можно исключать отдельно для профилей Steam и EXBO. Открытый замер можно выбрать для следующих запусков.
- После второй неудачной пробы узел выбывает из проверки. Остальные получают до десяти проб.
- Windows CI запускает проверку интерфейса на синтетических профилях, истории и состоянии компонента.

- Check connection shows the tunnel name and address from the game's Override entry. An established connection is reported separately.
- Auto shows candidates, the measurement source and excluded groups per profile. Nodes are dropped after a second failed probe. Windows CI now runs the WPF interface checks.

# RouteScope 3.2.2

- В «Мои узлы» можно выбрать до 12 туннелей отдельно для Steam и EXBO. Если список задан, RouteScope не подставляет адрес за его пределами.
- Автовыбор делает 10 проб вместо 5. Учитываются оба участка маршрута, джиттер, скачки задержки, пропуски ответов и лимиты. Если проверку не прошёл ни один узел, выбор остаётся за игрой.
- **My nodes** lets you shortlist up to 12 tunnels per profile. Auto mode uses 10 probes, both legs of the route, delay variation, missing replies and limit flags. If no node qualifies, the game selects the route.

# RouteScope 3.2.1

- Проверка обновлений в настройках, ручное скачивание ZIP с проверкой SHA-256.
- Документы собраны в папку Documents. Интерфейс различает конфликты, ошибки прав, отсутствие компонента, небезопасный путь и ошибки файлов. Удалены лишние административные команды.
- Settings now offers update checks and verified ZIP downloads. Notices are grouped under Documents. Administrative errors have specific messages and unused commands were removed.

# RouteScope v3.2.0

- Переход на .NET 10.0.16. Выбор профиля ограничен настроенными папками. Добавлены предупреждения об античите и системной области действия IFEO.
- Убран вывод результата повышенного процесса в файл. Программа использует код завершения. Удалены запасной путь установки и режим планирования.
- Updated to .NET 10.0.16. Unmatched game folders retain their original arguments. Administrative operations return exit codes only. Removed the external component fallback and planning mode.

# RouteScope v3.1.5

- Компонент запуска собирается вместе с приложением из одной версии исходников. Добавлены скрипт сборки и проверка наличия компонента.
- Время сборки больше не меняет контрольную сумму компонента при одинаковых исходниках и инструментах.
- Обновлены проверки интерфейса для случая, когда установленная версия компонента отличается от встроенной.
- The build script compiles the component and app from the same source revision and checks that the component is present.
- Building at different times with identical inputs and tools no longer changes the component hash.
- UI tests now account for a previously installed component of a different version.

# RouteScope v3.1.4

- Эффект замены символов в заголовках и подписях при движении мыши в режиме ASCII.
- Temporary glyph substitutions on hover in ASCII mode. Measured values remain readable.

# RouteScope v3.1.3

- Символы следуют за движением мыши и постепенно возвращаются на место после остановки курсора.
- ASCII glyphs follow the pointer and settle back into position after movement stops.

# RouteScope v3.1.2

- При наведении по ASCII-фону проходит волна без эффекта лупы.
- Hovering over ASCII now creates a local ripple without magnification.

# RouteScope v3.1.1

- Широкие GIF заполняют шапку с плавным затемнением краёв. Небольшие остаются по центру.
- Wide GIFs fill the header with fading edges. Smaller GIFs stay centered.

# RouteScope v3.1.0

- GIF в шапке заменяет ASCII по всему окну. Добавлены автопалитра, статичный кадр и возврат к ASCII.
- Обновлены шрифт и значок замера. Развёрнутое окно учитывает панель задач Windows.

- Custom GIF header with automatic colors, a still mode and full ASCII replacement. Restore ASCII in Settings.
- Updated typography and measurement icon. Maximized windows respect the Windows taskbar.

# RouteScope v3.0.0

## Русский

- При первом запуске можно выбрать язык и анимацию. Настройки доступны через шестерёнку рядом с историей.
- Русский и английский интерфейс, подсказки, HTML-отчёты и CSV.
- Монохромный ASCII-фон с реакцией на курсор. В статичном режиме движение отключено.
- Сравнение туннелей по задержке, джиттеру и неудачным пробам. История и сравнение двух серий в отчёте.
- Раздельные профили Steam и EXBO, ручной и автоматический выбор, проверка подключения по журналу.

Для Windows x64 скачайте **RouteScope-v3.0.0-win-x64.zip**. Перед удалением приложения снимите установленный компонент запуска через **Маршрут → Удалить компонент**. Системная настройка Windows IFEO сохраняется после закрытия окна.

## English

- Choose a language and animation preference on first launch. Use the gear next to History to change them.
- Russian and English interface, tooltips, HTML reports and CSV exports.
- A monochrome ASCII background with pointer interaction and an optional static mode.
- Latency, jitter and failure statistics, saved runs and side-by-side comparisons.
- Separate Steam and EXBO profiles, manual and automatic selection, and connection checks using the game log.

Download **RouteScope-v3.0.0-win-x64.zip** for Windows x64. Before deleting the app, remove the optional launch component via **Route → Remove component**. Its Windows IFEO setting persists after the window closes.

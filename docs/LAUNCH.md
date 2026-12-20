# Почему используется NtCreateUserProcess

Компонент запуска уже вызывается Windows как обработчик IFEO для имени исполняемого файла. Повторный запуск того же файла через обычный CreateProcess из этого обработчика может снова вызвать сам обработчик. В текущей архитектуре NtCreateUserProcess выбран для предотвращения такой рекурсии. Это зависимость выбранной схемы запуска, а не требование измерений сети.

В отличие от публичного Win32 API, этот внутренний интерфейс и структуры Windows не имеют гарантии стабильности для приложений. После обновления Windows возможен отказ запуска. Область действия IFEO системная. Передача исходных аргументов не исключает участия компонента в запуске других игр. Совместимость с их античитами и позиция EXBO не подтверждены. Для одних замеров компонент не нужен. Удаление выполняется через «Маршрут → Удалить компонент».

## Design rationale

The optional IFEO handler already runs in response to a launch request. Starting the same executable through CreateProcess from that handler could invoke it again. The current implementation uses NtCreateUserProcess to avoid recursive invocation. The internal Windows interface has no stable application compatibility guarantee. Windows updates can break startup. The setting is system-wide and may affect other games even when arguments are unchanged. Anti-cheat compatibility and EXBO approval have not been verified. Measurements require no launch handler. Use Route → Remove component to uninstall it.

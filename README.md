# Квитанції

Програма для Windows 10/11 (x64): друкує PDF-квитанції з Telegram по 5 на аркуш А4.

[Завантажити останню версію](https://github.com/nikileaks1201-ai/kvytantsii/releases/latest/download/Kvytantsii.exe)

- Програма сама перевіряє нові випуски під час запуску й оновлюється.
- Друкує також аркуш із 5 чистими бланками для показників: послуга надрукована, рік, місяць і показники вписують від руки.
- Квитанції нікуди не надсилаються, вони лишаються на комп'ютері.
- Кожна зміна в гілці `main` після перевірок стає новим випуском.
- Збірка (.NET SDK 10): `dotnet publish app -c Release -o out`
- Перевірка (Windows): `dotnet run --project tests -- tests/pdf result.docx`
- Налаштування: `%LocalAppData%\Kvytantsii` (`printed.txt`: уже надруковані, `folder.txt`: інша папка Telegram)

PDF відображає [PDFium](https://pdfium.googlesource.com/pdfium/). Квитанції в `tests/pdf` вигадані.

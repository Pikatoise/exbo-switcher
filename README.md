<p align="center"><strong>Русский</strong> | <a href="README.en.md">English</a></p>

<h1 align="center"><img src="assets/switcher.png" width="48" alt=""> EXBO Switcher</h1>

<p align="center">Переключайтесь между аккаунтами STALZONE в EXBO Launcher прямо из трея Windows.</p>

<p align="center">
  <a href="https://github.com/Pikatoise/exbo-switcher/releases/download/v1.1.2/ExboSwitcher_v1.1.2.zip"><img src="https://img.shields.io/badge/%D0%A1%D0%BA%D0%B0%D1%87%D0%B0%D1%82%D1%8C-v1.1.2-0969DA?style=for-the-badge" alt="Скачать ExboSwitcher_v1.1.2.zip"></a>
</p>

<!-- virustotal:start -->
<p align="center">🛡️ VirusTotal · <a href="https://www.virustotal.com/gui/file/9eed1865054a7d27fcc052a80cc4274aeb9e4e2168ec937e30a01d24bea074c7">ZIP (0/67)</a> · <a href="https://www.virustotal.com/gui/file/bab09a0813fe9fe9f367fd911232ef0be726a074a2bc5272aaf5cf711432d91b">EXE (0/70)</a></p>
<!-- virustotal:end -->

<p align="center">
  <img src="https://img.shields.io/badge/Windows-x64-0078D4?style=flat-square" alt="Windows x64">
  <img src="https://img.shields.io/badge/.NET-11-512BD4?style=flat-square" alt=".NET 11">
  <img src="https://img.shields.io/badge/WinUI-3-0078D4?style=flat-square" alt="WinUI 3">
  <a href="LICENSE"><img src="https://img.shields.io/badge/License-MIT-64748B?style=flat-square" alt="Лицензия MIT"></a>
</p>

<p align="center"><a href="https://pikatoise.github.io/exbo-switcher/">Сайт проекта</a> · <a href="#возможности">Возможности</a> · <a href="#скриншоты">Скриншоты</a> · <a href="#быстрый-старт">Быстрый старт</a> · <a href="#faq">FAQ</a></p>

<p align="center"><img src="docs/assets/readme/trailer.webp?v=111" width="900" alt="При первом запуске включают автоматический запуск игры, добавляют SilentFox в избранное и выбирают его в трее для запуска STALZONE."></p>

<p align="center"><em>Демо версии 1.1.1. Финальная заставка иллюстрирует запуск игры.</em></p>

## О проекте

**EXBO Switcher** — бесплатный менеджер аккаунтов с открытым исходным кодом для тех, кто играет в STALZONE (ранее STALCRAFT: X) через EXBO Launcher на Windows.

Войдите в каждый аккаунт через лаунчер и сохраните его в отдельном профиле. При смене профиля Switcher восстановит сеанс, путь установки и настройку автовхода, затем запустит или перезапустит EXBO Launcher. Пока сеанс действителен, повторно вводить пароль не придётся.

## Зачем нужен EXBO Switcher?

| Задача | Как это сделать в Switcher |
| --- | --- |
| Сменить аккаунт | Дважды щёлкните по профилю или выберите его и нажмите Enter. |
| Запустить лаунчер из трея | Добавьте профиль в избранное и выберите его в меню Switcher в трее Windows. |
| Сразу запустить STALZONE | Включите автоматический запуск игры и выберите профиль с автовходом. |
| Различать аккаунты с похожими логинами | Дайте профилям понятные имена, назначьте цвета и добавьте заметки. |
| Продолжить игру на своём ноутбуке | Экспортируйте профиль на домашнем ПК и импортируйте файл `.exrg` на ноутбуке. |

> **Никому не передавайте файл `.exrg`.** Любой, у кого есть этот файл, может импортировать профиль без пароля и получить доступ к аккаунту.

Чтобы освободить память на время игры, отключите «Сворачивать в трей» в разделе «Лаунчер игры». Тогда EXBO Launcher закроется при запуске игры. Для самого Switcher эта настройка находится в разделе «Приложение».

Когда оба приложения были свёрнуты в трей, Switcher занимал в среднем **на 75% меньше оперативной памяти**, чем EXBO Launcher.

| Приложение в трее | Средний расход памяти |
| --- | ---: |
| EXBO Launcher | 231,7 МиБ |
| EXBO Switcher | 57,5 МиБ |

<details>
<summary>Как измеряли расход памяти</summary>

На одном ПК мы одновременно измеряли рабочий набор обоих процессов в Windows (`WorkingSet64`) раз в секунду. В таблице приведены средние значения за 30 замеров. Разница в 75% относится только к этим процессам. На вашем ПК результаты могут отличаться.

</details>

## Конфиденциальность и правила использования

**Профили обрабатываются полностью локально.** Switcher не отправляет данные аккаунтов, сеансы или настройки на внешние серверы и не собирает телеметрию. Кнопка в окне установки открывает сайт Microsoft в браузере, а ссылка в настройках — GitHub. Сам EXBO Launcher подключается к сети самостоятельно.

> **Неофициальный проект.** EXBO Switcher не связан с EXBO. Разработчик не претендует на права на игру, лаунчер, названия или товарные знаки EXBO. Все права на них принадлежат соответствующим правообладателям.
>
> Используйте Switcher только в личных целях и только со своими аккаунтами. Соблюдайте правила игры и пользовательское соглашение EXBO. Не передавайте другим людям свои профили и данные сеансов.

## Возможности

- **Поиск и сортировка.** Ищите профили по имени и закрепляйте избранные в начале списка.
- **Обновление сеанса.** Нажмите **Авторизоваться и обновить сессию**, войдите в тот же аккаунт и вернитесь в Switcher.
- **Добавление профилей.** Нажмите **Добавить профиль** и выберите **Реестр** для текущего аккаунта лаунчера или **Импорт .reg/.exrg** для файлов. Файлы можно перетащить в главное окно, дополнить список или убрать лишнее перед импортом.
- **Фоновая работа.** Доступны компактный вид списка, автозапуск при входе в Windows и сворачивание в трей при закрытии.

## Технологии

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="https://skillicons.dev/icons?i=cs,dotnet&amp;theme=dark">
  <source media="(prefers-color-scheme: light)" srcset="https://skillicons.dev/icons?i=cs,dotnet&amp;theme=light">
  <img src="https://skillicons.dev/icons?i=cs,dotnet&amp;theme=light" alt="C#, .NET">
</picture>

## Технические решения

### Native AOT и WinUI 3

Среда выполнения .NET входит в исполняемый файл x64. Для WinUI 3 нужен общий компонент Windows App Runtime 2 (x64).

### Локальное хранение

Switcher хранит данные в `%LOCALAPPDATA%\ExboSwitcher`. Windows DPAPI защищает каталог профилей в рамках текущей учётной записи Windows. Экспортированные файлы можно перенести на другой компьютер, поэтому для них действуют другие правила доступа.

## Скриншоты

<details>
<summary>Показать две анимации и четыре скриншота</summary>

<p align="center"><img src="docs/assets/readme/compact.webp?v=111" width="760" alt="При сужении окна карточка профиля скрывается, а список остаётся видимым"></p>

<p align="center"><em>Сузьте окно, чтобы скрыть карточку профиля. Для переключения дважды нажмите на имя в списке.</em></p>

<p align="center"><img src="docs/assets/readme/tray.webp?v=110" width="396" alt="Избранные профили в трее"></p>

<p align="center"><em>Выберите избранный профиль прямо в трее.</em></p>

<p align="center"><img src="docs/assets/readme/editor.webp?v=110" width="398" alt="Смена цвета метки RiftWalker на красный и редактирование заметки"></p>

<p align="center"><em>Задайте имя, цвет и заметку для профиля.</em></p>

<p align="center"><img src="docs/assets/readme/import.webp?v=111" width="580" alt="Вкладка «Импорт .reg/.exrg» с выбранным файлом NightStalker.reg"></p>

<p align="center"><em>Перед импортом проверьте имя профиля и папку установки.</em></p>

<p align="center"><img src="docs/assets/readme/setup.webp?v=110" width="580" alt="Первоначальная настройка Switcher и EXBO Launcher"></p>

<p align="center"><em>Включите автоматический запуск игры при первой настройке, чтобы запускать STALZONE при выборе профиля с автовходом.</em></p>

<p align="center"><img src="docs/assets/readme/settings.webp?v=110" width="580" alt="Автоматический запуск игры, сворачивание в трей и путь к EXBO Launcher"></p>

<p align="center"><em>Раскройте раздел «Лаунчер игры», чтобы изменить путь к EXBO Launcher, автозапуск игры или поведение лаунчера в трее.</em></p>

</details>

## Быстрый старт

**Требования** — Windows 10 (сборка 19041 или новее) или Windows 11, архитектура x64 и установленный EXBO Launcher. Отдельно устанавливать .NET не нужно.

<details>
<summary>Установить Switcher и сохранить первый профиль</summary>

1. Скачайте `ExboSwitcher_v1.1.2.zip` кнопкой вверху страницы. Распакуйте все шесть файлов в одну папку и запустите `ExboSwitcher.exe`.
2. Если Windows App Runtime отсутствует, нажмите «Открыть сайт Microsoft». На [странице загрузки](https://learn.microsoft.com/windows/apps/windows-app-sdk/downloads) выберите **Installer (x64)** для Windows App SDK 2.x версии 2.7.2 или новее. Установите компонент и снова запустите Switcher.
3. Проверьте параметры автозапуска и работы в трее. Примените их или пропустите настройку. Если Switcher не нашёл лаунчер, нажмите на шестерёнку и выберите `ExboLauncher.exe`.
4. Войдите в аккаунт через EXBO Launcher. Вернитесь в Switcher и подтвердите сохранение профиля или нажмите **Добавить профиль** и сохраните профиль на вкладке «Реестр».
5. Повторите эти шаги для остальных аккаунтов. Выберите сохранённый профиль и нажмите **Войти**, чтобы открыть лаунчер с этим профилем.

</details>

> **Храните экспортированные файлы в тайне.** Любой, у кого есть ваш файл `.exrg`, может импортировать его в Switcher без пароля и получить доступ к аккаунту. Экспорт реестра EXBO тоже может содержать данные сеанса.

## FAQ

<details>
<summary><strong>Как быстро переключаться между аккаунтами STALZONE?</strong></summary>

Дважды щёлкните по сохранённому профилю в EXBO Switcher. Если добавите профиль в избранное, его можно будет выбрать прямо в меню значка Switcher в трее Windows.

</details>

<details>
<summary><strong>Как запускать STALZONE при выборе профиля?</strong></summary>

В настройках откройте раздел «Лаунчер игры» и включите «Автоматический запуск игры». Выберите профиль с автовходом и действующим сеансом. EXBO Launcher откроется в фоне и запустит STALZONE. Перед сменой аккаунта закройте игру.

</details>

<details>
<summary><strong>Можно ли сохранить несколько аккаунтов EXBO?</strong></summary>

Да. Войдите в первый аккаунт через EXBO Launcher и нажмите **Добавить профиль** в Switcher. Повторите эти действия для каждого своего аккаунта. Дайте профилям разные имена, чтобы их было легко различать.

</details>

<details>
<summary><strong>Нужно ли каждый раз вводить пароль?</strong></summary>

Пока лаунчер принимает сохранённый сеанс, повторно вводить пароль не нужно. Если лаунчер снова запросит вход, войдите в тот же аккаунт через EXBO Launcher, вернитесь в Switcher и подтвердите обновление профиля.

</details>

<details>
<summary><strong>Можно ли переключать аккаунты Steam?</strong></summary>

Нет. Switcher работает с профилями EXBO Launcher. Для него нужен установленный `ExboLauncher.exe`. Переключение учётных записей Steam не поддерживается.

</details>

<details>
<summary><strong>Где хранятся профили?</strong></summary>

На вашем компьютере в `%LOCALAPPDATA%\ExboSwitcher`. Windows защищает сохранённые профили с помощью DPAPI для текущей учётной записи. Экспортированные файлы `.exrg` можно импортировать на другом компьютере без пароля, поэтому никому их не передавайте.

</details>

<details>
<summary><strong>Получает ли разработчик данные моих аккаунтов?</strong></summary>

Нет. Switcher не отправляет разработчику данные аккаунтов или сеансов и не собирает телеметрию. Авторизация проходит в самом EXBO Launcher.

</details>

<details>
<summary><strong>Это официальная программа EXBO?</strong></summary>

Нет. EXBO Switcher — независимый проект с открытым исходным кодом. Используйте его только со своими аккаунтами и соблюдайте правила игры.

</details>

<details>
<summary><strong>Как проверить скачанный ZIP-архив?</strong></summary>

Откройте PowerShell в папке с архивом и выполните команду ниже, подставив имя своего файла. Сравните значение `Hash` с SHA-256 для ZIP-архива на [странице релиза v1.1.2](https://github.com/Pikatoise/exbo-switcher/releases/tag/v1.1.2). Если значения отличаются, не запускайте программу.

```powershell
Get-FileHash -Algorithm SHA256 -LiteralPath .\ExboSwitcher_v1.1.2.zip
```

</details>

## Лицензия

Исходный код проекта распространяется по [лицензии MIT](LICENSE).

<p align="center"><a href="https://github.com/Pikatoise"><img src="https://avatars.githubusercontent.com/u/89105378?v=4" width="48" alt="Pikatoise"></a></p>
<p align="center"><strong>Pikatoise</strong> · <a href="https://github.com/Pikatoise">GitHub</a></p>

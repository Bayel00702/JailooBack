# Этап 5C: безопасность

Миграция не нужна, схема БД не меняется.

## Что изменилось
| Что | Как работает |
|---|---|
| Проверка настроек при старте | Вне разработки приложение **не запустится** с моком SMS, моком оплаты, коротким секретом вебхука оплаты, Telegram-токеном без секрета вебхука. Мок можно разрешить явно: `Security:AllowMockProviders=true` (только стенд без реальных людей) |
| Swagger | Только в разработке. Вне неё включается `Swagger:Enabled=true` |
| Заголовки безопасности | `X-Content-Type-Options`, `X-Frame-Options`, `Referrer-Policy`, `Permissions-Policy`; для `/api`: `Cache-Control: no-store`, `Content-Security-Policy`; HSTS вне разработки |
| Общий лимит запросов | 240 в минуту с IP на всё API (вебхуки и `/health` исключены: их защищает подпись). Именованные лимиты auth, quote, bookings остались |
| Лимит отправки SMS | не больше 500 кодов в час по всей системе (к лимитам по номеру и IP) |
| Размер запроса | не больше 1 МБ |
| JWT | разрешён только алгоритм HS256; заблокированный хозяин теряет доступ сразу, а не через 15 минут |
| IP за прокси | `Security:BehindProxy=true` (включать, только если API доступно лишь через прокси) |
| Админка по IP | `Security:AdminAllowedIps="1.2.3.4,5.6.7.8"`: остальным ответ 404. Опечатка в адресе останавливает запуск |
| Первый боевой админ | `Bootstrap:AdminPhone="+996..."`: пользователь создаётся с ролью admin |

## Установка
```powershell
$tmp = Join-Path $env:TEMP "jailoo5c"
Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
Expand-Archive "$HOME\Downloads\Jailoo-stage5c-patch.zip" $tmp
Copy-Item "$tmp\*" "." -Recurse -Force
dotnet build
dotnet test
dotnet run --project src/Jailoo.Api
```
В разработке всё работает как раньше: Swagger, мок SMS и мок оплаты включены.

## Для боевого запуска (переменные окружения сервера)
| Переменная | Зачем |
|---|---|
| `ASPNETCORE_ENVIRONMENT=Production` | включает проверки |
| `ConnectionStrings__Default` | база (только в окружении, не в файлах) |
| `Jwt__Key` | не короче 32 символов, случайный |
| `Payments__Mock__Secret` | не короче 32 символов (пока оплата мок) |
| `Security__AllowMockProviders=true` | только пока нет настоящих SMS и оплаты, и только для стенда |
| `Cors__Origins__0=https://ваш-домен` | домен фронта |
| `AllowedHosts=api.ваш-домен` | домен API |
| `Security__BehindProxy=true` | если API за прокси хостинга |
| `Security__AdminAllowedIps=...` | необязательно: IP админов |
| `Bootstrap__AdminPhone=+996...` | телефон первого админа |
| `Telegram__BotToken`, `Telegram__WebhookSecret`, `Telegram__BotUsername` | бот |

## Демо-данные и боевая база
Демо-админ `+996700000000` и демо-хозяин `+996700000001` создаются сидером **только в разработке** и записываются в ту базу, к которой подключён проект. Для боевого запуска:
1. Создайте в Neon **новую отдельную ветку или проект** для продакшена.
2. Примените миграции к ней.
3. Задайте `Bootstrap__AdminPhone` на реальный номер владельца.
4. Никогда не запускайте проект в режиме Development с этой строкой подключения.

## Что остаётся на ваше решение
- Второй фактор (TOTP) для админа. Пока защита: вход по SMS и список IP.
- Капча на `/auth/otp/send` (появится вместе с настоящим SMS-провайдером).
- Проверка зависимостей: `dotnet list package --vulnerable --include-transitive`.

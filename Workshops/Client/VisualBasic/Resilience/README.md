# Client · 3x · Resilience & Scaling

Keep working across connection loss and scale out consumers.

| Class | Teaches |
|---|---|
| `_31_SessionsReconnectAndLifecycle` | persistent session, offline queue, automatic reconnect, lifecycle handlers |
| `_32_AsyncApi` | the same MQTT flow using awaited Tasks instead of blocking calls |
| `_33_SharedSubscriptions` | load-balance a job stream across two workers |

Run:

~~~powershell
dotnet run --project "Workshops/Client/VisualBasic/Resilience/_31_SessionsReconnectAndLifecycle"
~~~

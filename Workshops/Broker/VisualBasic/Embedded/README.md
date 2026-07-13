# Broker · 2x · Embedded

Host the broker inside your own .NET application and exchange data in-process.

| Class | Teaches |
|---|---|
| `_21_EmbeddedBrokerInDotnetApp` | own the lifecycle; in-process publish (metadata, batch, JSON) and an in-process command handler |
| `_22_RetainedMessagesAndSessions` | retained replay and deletion through the embedded API; sessions explained |

Run:

~~~powershell
dotnet run --project "Workshops/Broker/VisualBasic/Embedded/_21_EmbeddedBrokerInDotnetApp"
~~~

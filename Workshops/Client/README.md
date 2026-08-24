# PLCcom MQTT — Client Workshops

Thirteen hands-on workshops for the **high-level PLCcom MQTT client**, grouped into four topics. Each class is a self-contained console project you can read while it runs.

## How a workshop is built

Every workshop follows the same readable shape, so once you know one you know them all:

1. **MIT header** and a plain-English class comment (*what · when · MQTT terms · expected result*).
2. A **visible license block** — this is where you paste your credentials. It ships with two
   empty strings, and passing two empty strings runs the library for 15 minutes during a debug
   session, so you can start right away:
   ~~~csharp
   private const string LicenseUser   = "";
   private const string LicenseSerial = "";
   ~~~
3. A **visible broker endpoint** you can change or override:
   ~~~csharp
   private const string BrokerEndpoint = "mqtt://localhost:1883";
   ~~~
4. A **framed explanation box** printed as the very first thing when it runs.
5. Clearly numbered steps with *why* comments and **visible result/quality checks**.

No client workshop starts its own broker — a **client-only license is enough**. Point each workshop at a broker workshop, the broker tool, or a local Mosquitto.

## The workshops

| Group (folder) | Class | Teaches |
|---|---|---|
| **GettingStarted** (1x) | `_11_FirstConnection` | connect, protocol, Topic Name vs Filter, QoS 1 |
| | `_12_PublishSubscribeAndQos` | QoS 0/1/2, wildcards |
| | `_13_RetainedMessagesAndLastWill` | retained set/read/delete, Last Will |
| **Mqtt5** (2x) | `_21_Mqtt5MessageProperties` | Content Type, Payload Format, User Properties, Message Expiry, Topic Alias |
| | `_22_Mqtt5SubscriptionOptions` | Subscription Identifier, No Local, Retain As Published, Retain Handling |
| | `_23_RequestResponse` | Response Topic, Correlation Data (visible responder client) |
| | `_24_JsonMapping` | publish/parse a .NET object as JSON |
| **Resilience** (3x) | `_31_SessionsReconnectAndLifecycle` | persistent session, offline queue, reconnect, lifecycle handlers |
| | `_32_AsyncApi` | non-blocking Task-based API with async/await |
| | `_33_SharedSubscriptions` | load-balancing consumers |
| **Security** (4x) | `_41_SecureConnection` | TLS, WSS, mutual TLS, client-side PKI options (plus an optional custom remote-certificate validator) |
| | `_42_DiagnosticsAndErrorHandling` | diagnostic listener, level filter, Quality, error handling |
| | `_43_EnhancedAuthentication` | client-side MQTT 5 enhanced authentication: method + token and AUTH challenges |

## Running

Every workshop ships in both **C#** (under `CSharp/`) and **Visual Basic** (under `VisualBasic/`) — swap that path segment to run the other language. From the repository root, start a broker first (or a local Mosquitto), then a client:

~~~powershell
dotnet run --project "Workshops/Broker/CSharp/Basics/_11_FirstBroker"
dotnet run --project "Workshops/Client/CSharp/GettingStarted/_11_FirstConnection"
~~~

Override the broker address without editing the file:

~~~powershell
$env:PLCCOM_MQTT_WORKSHOP_ENDPOINT = "mqtt://localhost:1883"
~~~

`_43` needs a broker whose enhanced authenticator accepts its method/token — pair it with Broker workshop `_32`. The complete PLCcom MQTT documentation lives at [docs.plccom.net](https://docs.plccom.net/).

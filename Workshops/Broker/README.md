# PLCcom MQTT — Broker Workshops

Ten hands-on workshops for the **PLCcom MQTT broker**, grouped into four topics. The broker workshops are broker-only: they never reference the client API. Where a client is useful as a counterpart, the workshop names the matching client workshop.

## How a workshop is built

The same readable shape as the client workshops:

1. **MIT header** and a plain-English class comment (*what · when · MQTT terms · expected result*).
2. A **visible license block** (a broker or broker+client license is required for uninterrupted
   work). It ships with two empty strings, and passing two empty strings runs the library for
   15 minutes during a debug session, so you can start right away:
   ~~~csharp
   private const string LicenseUser   = "";
   private const string LicenseSerial = "";
   ~~~
3. A **framed explanation box** printed first.
4. Numbered steps with *why* comments and **visible result/quality checks**.

## The workshops

| Group (folder) | Class | Teaches |
|---|---|---|
| **Basics** (1x) | `_11_FirstBroker` | smallest standalone broker, bound port, clean stop |
| | `_12_ListenersAndBindings` | multiple TCP ports + WebSocket, bind addresses, named listeners |
| | `_13_SecureListeners` | plain TCP + TLS (mqtts) + secure WebSocket (wss) |
| | `_14_AllListenerTypes` | all four transports on one broker + **per-port certificate** |
| **Embedded** (2x) | `_21_EmbeddedBrokerInDotnetApp` | own the lifecycle; in-process publish/listen, metadata, batch, JSON |
| | `_22_RetainedMessagesAndSessions` | retained replay & deletion; sessions/queues |
| **Security** (3x) | `_31_AccessControl` | access validator, deny-by-default, topic authorization, denials |
| | `_32_AuthenticationAndPki` | username/password, MQTT 5 enhanced auth, PKI/mTLS |
| **Service** (4x) | `_41_CustomStores` | durable retained/session storage you own |
| | `_42_AdminAndDiagnostics` | admin snapshot, counter reset, diagnostic listener |

## Running

Every workshop ships in both **C#** (under `CSharp/`) and **Visual Basic** (under `VisualBasic/`) — swap that path segment to run the other language. Broker workshops start their own broker, so they run on their own:

~~~powershell
dotnet run --project "Workshops/Broker/CSharp/Basics/_11_FirstBroker"
~~~

To see access control or a first connection live, run a client workshop or a standard MQTT client against the printed address.

The complete PLCcom MQTT documentation lives at [docs.plccom.net](https://docs.plccom.net/).

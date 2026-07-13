# Broker · 1x · Basics

Start brokers and choose where and how they accept clients.

| Class | Teaches |
|---|---|
| `_11_FirstBroker` | the smallest standalone broker: start, read the bound port, stop cleanly |
| `_12_ListenersAndBindings` | several TCP ports plus a WebSocket listener on one broker, named listeners |
| `_13_SecureListeners` | plain TCP + TLS (mqtts) + secure WebSocket (wss) with an auto-created certificate |
| `_14_AllListenerTypes` | all four transports on one broker, with a per-port certificate |

Run:

~~~powershell
dotnet run --project "Workshops/Broker/VisualBasic/Basics/_11_FirstBroker"
~~~

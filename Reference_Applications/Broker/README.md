# PLCcom MQTT — Broker Tool (Reference Application)

A complete WPF desktop application for the **PLCcom MQTT broker**. It starts a configurable broker you can inspect and drive by hand — a perfect counterpart to the Client Tool or to any external MQTT client.

## What you can do

- Start a broker with **TCP, multiple TCP ports, WebSocket, TLS and secure WebSocket** listeners.
- Assign **per-port server certificates** and manage TLS material with a certificate manager dialog.
- **Publish** application values and **listen** to topics **in-process** — no network client needed.
- Watch **retained state**, sessions and **queued messages**.
- Enable **access validation** (username/password, topic authorization) and see denied connections.
- Read **statistics / admin snapshots** and **diagnostics** with a selectable log level.
- Switch the interface between **German and English**; integrated help is included.

## Run it

~~~powershell
dotnet run --project "Reference_Applications/Broker/PLCcom MQTT Broker.csproj"
~~~

Or set **PLCcom MQTT Broker** as the startup project in Visual Studio and press F5. The tool requires Windows (WPF).

Enter your PLCcom MQTT license in the application when prompted. Left blank, the library runs for 15 minutes during a debug session, so you can try the tool out first - after that, operation stops; a free 14-day trial license is available at https://www.indi-an.com/en/plccom/mqtt/mqtt-download/. This is a reference/testing application — see the [Safety Notice](../../README.md#%EF%B8%8F-safety-notice) before using it against real equipment.

# PLCcom MQTT — Client Tool (Reference Application)

A complete WPF desktop application for the **high-level PLCcom MQTT client**. Where the console workshops teach one feature at a time, this tool lets you click through the whole client surface against a real broker — a PLCcom broker workshop, the Broker Tool, Mosquitto or any compatible MQTT broker.

## What you can do

- Connect over **MQTT 3.1.1 or MQTT 5** to any broker (`mqtt`, `ws`, `mqtts`, `wss`).
- **Publish** and **subscribe** with QoS 0/1/2, retained messages and topic wildcards.
- Set and read **MQTT 5 properties**: content type, payload format, user properties, message expiry, response topic, correlation data, subscription identifiers.
- Try **request/response**, **retained deletion** and **Last Will**.
- Configure **TLS / mTLS / WSS** with certificates, including a certificate manager dialog.
- Watch **diagnostics** (severity, category, code) with a selectable log level.
- Switch the interface between **German and English**; integrated help is included.

## Run it

~~~powershell
dotnet run --project "Reference_Applications/Client/PLCcom MQTT Client.csproj"
~~~

Or set **PLCcom MQTT Client** as the startup project in Visual Studio and press F5. The tool requires Windows (WPF).

Enter your PLCcom MQTT license in the application when prompted. Left blank, the library runs for 15 minutes during a debug session, so you can try the tool out first - after that, operation stops; a free 14-day trial license is available at https://www.indi-an.com/en/plccom/mqtt/mqtt-download/. This is a reference/testing application — see the [Safety Notice](../../README.md#%EF%B8%8F-safety-notice) before using it against real equipment.

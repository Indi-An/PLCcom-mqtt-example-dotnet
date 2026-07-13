# Client · 2x · MQTT 5 Features

The MQTT 5 features that make payloads self-describing and flows structured.

| Class | Teaches |
|---|---|
| `_21_Mqtt5MessageProperties` | Content Type, Payload Format, User Properties, Message Expiry, Topic Alias |
| `_22_Mqtt5SubscriptionOptions` | Subscription Identifier, No Local, Retain As Published, Retain Handling |
| `_23_RequestResponse` | Response Topic and Correlation Data with a visible responder client |
| `_24_JsonMapping` | publish a .NET object as JSON and read it back as the same type |

These workshops need an MQTT 5 broker (a broker workshop or a current Mosquitto).

Run:

~~~powershell
dotnet run --project "Workshops/Client/VisualBasic/Mqtt5/_21_Mqtt5MessageProperties"
~~~

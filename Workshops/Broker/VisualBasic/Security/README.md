# Broker · 3x · Security

Decide who may connect and what they may do.

| Class | Teaches |
|---|---|
| `_31_AccessControl` | an access validator for CONNECT/PUBLISH/SUBSCRIBE with deny-by-default |
| `_32_AuthenticationAndPki` | username/password, MQTT 5 enhanced authentication and where PKI/mTLS fit |

Client Workshop 43 shows the client side of the enhanced-authentication method installed in `_32`.

Run:

~~~powershell
dotnet run --project "Workshops/Broker/VisualBasic/Security/_31_AccessControl"
~~~

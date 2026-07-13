# Client · 4x · Security & Operations

Secure the transport and operate the client in production.

| Class | Teaches |
|---|---|
| `_41_SecureConnection` | TLS, WSS and mutual TLS with client-side PKI options (plus an optional custom remote-certificate validator) |
| `_42_DiagnosticsAndErrorHandling` | diagnostic listener, level filtering, Quality checks, error handling |
| `_43_EnhancedAuthentication` | client-side MQTT 5 enhanced authentication: method + token and AUTH challenges |

`_41` needs a TLS-enabled broker (see Broker workshops `_13`/`_14`) and the broker certificate this client should trust. `_43` needs a broker whose enhanced authenticator accepts its method/token — pair it with Broker workshop `_32`.

Run:

~~~powershell
dotnet run --project "Workshops/Client/VisualBasic/Security/_42_DiagnosticsAndErrorHandling"
~~~

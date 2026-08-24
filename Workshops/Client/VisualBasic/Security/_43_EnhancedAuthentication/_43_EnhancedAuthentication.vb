' MIT License
' Copyright (c) Indi.An GmbH
'
' Permission is hereby granted, free of charge, to any person obtaining a copy
' of this software and associated documentation files (the "Software"), to deal
' in the Software without restriction, including without limitation the rights
' to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
' copies of the Software, and to permit persons to whom the Software is
' furnished to do so, subject to the following conditions:
'
' The above copyright notice and this permission notice shall be included in all
' copies or substantial portions of the Software.
'
' THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
' IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
' FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
' AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
' LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
' OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
' SOFTWARE.

Imports System
Imports System.Text
Imports PLCcom.Mqtt.Client

''' <summary>
''' Workshop 43 - Enhanced Authentication (Security)
'''
''' <para>WHAT THIS WORKSHOP SHOWS<br/>
''' The CLIENT side of MQTT 5 Enhanced Authentication - an application-owned
''' challenge/response mechanism beyond username/password. The client sends an
''' Authentication Method and initial Authentication Data in CONNECT, and an
''' authenticator delegate answers any AUTH challenges the broker sends back
''' before the connection is accepted. Broker Workshop 32 shows the matching
''' broker side.</para>
'''
''' <para>WHEN YOU NEED THIS IN REAL APPLICATIONS<br/>
''' Custom identity schemes - signed tokens, one-time passwords, SASL-style
''' mechanisms - where a simple username/password is not enough and you want the
''' check to stay inside your own code, interoperable with any MQTT 5 broker.</para>
'''
''' <para>BROKER FOR THIS WORKSHOP<br/>
''' This client workshop needs a running MQTT 5 broker whose enhanced
''' authenticator accepts the method and token used below. Broker Workshop 32
''' installs exactly such an authenticator (method "plccom.token", token
''' "token-123"). No broker is embedded here, so a client-only PLCcom license is
''' enough. Override the endpoint with
''' PLCCOM_MQTT_WORKSHOP_ENDPOINT=mqtt://host:port .</para>
'''
''' <para>MQTT TERMS USED HERE<br/>
''' - Authentication Method : an MQTT 5 string naming the mechanism (here
'''                           "plccom.token"). Client and broker must agree on it.<br/>
''' - Authentication Data   : opaque bytes for the method (here the token). Sent
'''                           in CONNECT and in each AUTH packet.<br/>
''' - AUTH exchange         : after CONNECT the broker may send AUTH challenges;
'''                           the client's authenticator answers each one until the
'''                           broker accepts or rejects the connection.</para>
'''
''' <para>HOW THIS WORKSHOP IS WRITTEN<br/>
''' The whole flow is inline in Start(); the client-side authenticator you
''' implement (the actual extension point) is the small AnswerTokenChallenge
''' method at the bottom, mirroring the token authenticator of Broker 32.</para>
'''
''' <para>EXPECTED RESULT<br/>
''' The client connects using the enhanced-authentication method and token; the
''' CONNECT result is Good when the broker's authenticator accepts them.</para>
''' </summary>
Public Module _43_EnhancedAuthentication

    ' === YOUR PLCCOM LICENSE =================================================
    ' Important !!!!!!!!!!!!!!!!!!
    ' Enter your Username + Serial here! Please note: with blank fields the library runs
    ' for 15 minutes during a debug session. Both values can also come
    ' from configuration or an environment variable.
    ' A client-only license is sufficient for the client workshops.
    ' Free trial license (14 days, uninterrupted): https://www.indi-an.com/en/plccom/mqtt/mqtt-download/
    Private Const LicenseUser As String = ""
    Private Const LicenseSerial As String = ""
    ' =========================================================================

    ' === BROKER TO CONNECT TO ================================================
    ' A broker whose enhanced authenticator accepts the method/token below.
    ' Start Broker Workshop 32 (Authentication and PKI) for a matching authenticator.
    Private Const BrokerEndpoint As String = "mqtt://localhost:1883"
    ' =========================================================================

    ' The method and token this client presents. They must match what the broker's
    ' enhanced authenticator expects - here the exact values from Broker Workshop 32.
    Private Const AuthMethod As String = "plccom.token"
    Private Const AuthToken As String = "token-123"

    ''' <summary>Opens the console and runs the workshop.</summary>
    Public Sub Main()
        Console.OutputEncoding = System.Text.Encoding.UTF8
        Console.WriteLine("PLCcom MQTT Workshop 43 - Enhanced Authentication")
        Console.WriteLine()
        Try
            Start()
        Catch ex As Exception
            Console.WriteLine()
            Console.WriteLine("  This workshop needs a broker at " & ResolveBrokerEndpoint() &
                " whose enhanced authenticator accepts method '" & AuthMethod & "'.")
            Console.WriteLine("  Start Broker Workshop 32 (Authentication and PKI) and run again.")
            Console.WriteLine("  Technical detail: " & ex.Message)
        Finally
            Console.WriteLine()
            Console.Write("  Press ENTER to exit...")
            Console.ReadLine()
        End Try
    End Sub

    ''' <summary>Connects with MQTT 5 enhanced authentication and reports the result.</summary>
    Public Sub Start()
        Console.WriteLine("╔════════════════════════════════════════════════════════════════════════════╗")
        Console.WriteLine("║  What this workshop demonstrates                                           ║")
        Console.WriteLine("║                                                                            ║")
        Console.WriteLine("║  MQTT 5 Enhanced Authentication - the CLIENT side of a custom login.       ║")
        Console.WriteLine("║                                                                            ║")
        Console.WriteLine("║  The client sends an Authentication Method and token in CONNECT; your      ║")
        Console.WriteLine("║  authenticator answers any AUTH challenges until the broker accepts.       ║")
        Console.WriteLine("║                                                                            ║")
        Console.WriteLine("║  Method and token here match Broker Workshop 32 (method 'plccom.token').   ║")
        Console.WriteLine("║                                                                            ║")
        Console.WriteLine("║  Expected result: CONNECT is Good when the broker accepts the token.       ║")
        Console.WriteLine("╚════════════════════════════════════════════════════════════════════════════╝")
        Console.WriteLine()

        Console.WriteLine("  Broker endpoint : " & ResolveBrokerEndpoint())
        Console.WriteLine()

        ' -- Step 1: build the client with enhanced authentication ------------
        ' WithEnhancedAuthentication(method, initialData, authenticator) sends the
        ' method and the initial token in CONNECT and wires the authenticator
        ' delegate (AnswerTokenChallenge below - the extension point you own) to
        ' answer any broker challenges. This is the whole client-side setup.
        Dim client As PlccomMqttClient = New PlccomMqttClientBuilder().WithLicense(LicenseUser, LicenseSerial).
            WithIdentifier("plccom-workshop-43").
            WithEndpoint(ResolveBrokerEndpoint()).
            UseMqtt5().
            WithEnhancedAuthentication(AuthMethod, Encoding.UTF8.GetBytes(AuthToken), AddressOf AnswerTokenChallenge).
            WithKeepAliveSeconds(30).
            Build()

        Try
            ' -- Step 2: connect - the enhanced-auth handshake runs inside Connect()
            ' The method + token go out in CONNECT; if the broker challenges, the
            ' authenticator above answers, and only then is the result returned.
            Console.WriteLine("  Connecting with enhanced authentication (method '" & AuthMethod & "') ...")
            Dim connectResult As PlccomMqttConnectResult = client.Connect()
            If Not connectResult.IsGood Then
                Throw New InvalidOperationException("Enhanced-auth CONNECT failed: " &
                    connectResult.Quality.ToString() & " - " & connectResult.Message &
                    "  (the broker must accept method '" & AuthMethod & "' with this token; see Broker Workshop 32)")
            End If
            Console.WriteLine("  Connected. Negotiated protocol: " &
                connectResult.NegotiatedProtocolVersion.ToString())
            Console.WriteLine()
            Console.WriteLine("  Success: the broker accepted the enhanced-authentication token.")
            Console.WriteLine("  From here the client publishes and subscribes exactly like Workshop 11.")
        Finally
            client.Dispose()
        End Try
    End Sub

    ''' <summary>
    ''' The client-side authenticator you implement (a delegate target). It answers
    ''' broker AUTH challenges. This single-step token method simply resends the
    ''' same method and token; a real mechanism would compute a response from the
    ''' broker's challenge data (context.AuthenticationData).
    ''' </summary>
    Private Function AnswerTokenChallenge(context As PlccomMqttClientEnhancedAuthContext) As PlccomMqttClientEnhancedAuthResponse
        Console.WriteLine("    [enhanced-auth] answering broker challenge, step " & context.Step.ToString())
        Return PlccomMqttClientEnhancedAuthResponse.ContinueWith(
            context.AuthenticationMethod,
            Encoding.UTF8.GetBytes(AuthToken))
    End Function

    ' Small private helper, kept inside this same workshop module on purpose: it
    ' only resolves the broker endpoint (constant, or an optional environment
    ' variable override for automation). It carries no MQTT learning logic.
    Private Function ResolveBrokerEndpoint() As String
        Return If(Environment.GetEnvironmentVariable("PLCCOM_MQTT_WORKSHOP_ENDPOINT"), BrokerEndpoint)
    End Function

End Module

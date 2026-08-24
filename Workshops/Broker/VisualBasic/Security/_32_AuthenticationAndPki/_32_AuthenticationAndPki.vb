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
Imports System.Linq
Imports System.Net
Imports System.Text
Imports PLCcom.Mqtt.Broker

''' <summary>
''' Workshop 32 - Authentication and PKI (Security)
'''
''' <para>WHAT THIS WORKSHOP SHOWS<br/>
''' The ways a client proves who it is to the broker, and where PKI fits in.
''' Username/password authentication is decided in the access validator's CONNECT
''' check. MQTT 5 Enhanced Authentication is an optional challenge-style method
''' your code owns. Certificate authentication (mTLS) is configured on the TLS
''' listener and validated against the TLS options - the transport side is shown
''' in Broker Workshop 13.</para>
'''
''' <para>WHEN YOU NEED THIS IN REAL APPLICATIONS<br/>
''' Any broker that must know which client is connecting: simple deployments use
''' username/password, higher-assurance ones use client certificates (mTLS), and
''' custom identity systems use enhanced authentication tokens.</para>
'''
''' <para>MATCHING CLIENT<br/>
''' Client Workshop 41 (Secure Connection) shows the client side of TLS and mTLS;
''' Client Workshop 43 (Enhanced Authentication) shows the client side of the
''' enhanced-authentication method installed here.</para>
'''
''' <para>MQTT TERMS USED HERE<br/>
''' - Username/password      : credentials in CONNECT, checked by the validator.<br/>
''' - Enhanced Authentication: MQTT 5 AUTH exchange with an application method.<br/>
''' - Certificate / mTLS     : the TLS listener requires a client certificate.<br/>
''' - PKI store              : the folder structure the PKI helpers use to manage
'''                            certificates (own identity, trusted, issuer).</para>
'''
''' <para>EXPECTED RESULT<br/>
''' Valid credentials and a valid token are accepted; invalid ones are rejected
''' with a clear reason. No password or secret is ever printed.</para>
''' </summary>
Public Module _32_AuthenticationAndPki

    ' === YOUR PLCCOM LICENSE =================================================
    ' Important !!!!!!!!!!!!!!!!!!
    ' Enter your Username + Serial here! Please note: with blank fields the library runs
    ' for 15 minutes during a debug session. Both values can also come
    ' from configuration or an environment variable.
    ' A broker (or broker+client) license is required.
    ' Free trial license (14 days, uninterrupted): https://www.indi-an.com/en/plccom/mqtt/mqtt-download/
    Private Const LicenseUser As String = ""
    Private Const LicenseSerial As String = ""
    ' =========================================================================

    Private Const AuthMethod As String = "plccom.token"

    ''' <summary>Opens the console and runs the workshop.</summary>
    Public Sub Main()
        Console.OutputEncoding = System.Text.Encoding.UTF8
        Console.WriteLine("PLCcom MQTT Broker Workshop 32 - Authentication and PKI")
        Console.WriteLine()
        Try
            Start()
        Catch ex As Exception
            Console.WriteLine()
            Console.WriteLine("  The authentication scenario failed.")
            Console.WriteLine("  Technical detail: " & ex.Message)
        Finally
            Console.WriteLine()
            Console.Write("  Press ENTER to exit...")
            Console.ReadLine()
        End Try
    End Sub

    ''' <summary>Installs username/password and enhanced authentication and shows decisions.</summary>
    Public Sub Start()
        Console.WriteLine("╔════════════════════════════════════════════════════════════════════════════╗")
        Console.WriteLine("║  What this workshop demonstrates                                           ║")
        Console.WriteLine("║                                                                            ║")
        Console.WriteLine("║  How clients authenticate to the broker, and where PKI fits in.            ║")
        Console.WriteLine("║                                                                            ║")
        Console.WriteLine("║  Username/password: checked in the access validator's CONNECT decision.    ║")
        Console.WriteLine("║  Enhanced Auth: an optional MQTT 5 challenge method your own code owns.    ║")
        Console.WriteLine("║  Certificate / mTLS: a TLS listener can require a client certificate,      ║")
        Console.WriteLine("║  validated through its TLS options - see Broker Workshop 13 for the TLS    ║")
        Console.WriteLine("║  server side.                                                              ║")
        Console.WriteLine("║                                                                            ║")
        Console.WriteLine("║  Passwords and secrets are never logged.                                   ║")
        Console.WriteLine("║                                                                            ║")
        Console.WriteLine("║  Expected result: valid credentials and token are accepted, invalid ones   ║")
        Console.WriteLine("║  are rejected with a clear reason.                                         ║")
        Console.WriteLine("╚════════════════════════════════════════════════════════════════════════════╝")
        Console.WriteLine()

        ' -- Step 1: start the broker with both authentication hooks ----------
        ' WithAccessValidator(...) handles username/password (and topic policy);
        ' WithEnhancedAuthenticator(...) adds the optional MQTT 5 token method. A
        ' real deployment would usually pick one primary method; both are shown
        ' here so the API is visible in one place.
        Dim passwords As New WorkshopPasswordValidator()
        Dim tokens As New WorkshopTokenAuthenticator()
        Dim broker As PlccomMqttBroker = New PlccomMqttBrokerBuilder().WithLicense(LicenseUser, LicenseSerial).
            WithTcpPort(1883). ' standard MQTT port
            WithAccessValidator(passwords).
            WithEnhancedAuthenticator(tokens).
            Start()
        Try
            Console.WriteLine("  Broker running on mqtt://127.0.0.1:" & broker.BoundListeners(0).Port.ToString())
            Console.WriteLine()

            ' -- Step 2: username/password decisions --------------------------
            Console.WriteLine("  Username/password authentication:")
            Dim good As PlccomMqttBrokerAccessDecision = passwords.ValidateConnect(
                ConnectContext("panel-1", "operator", "secret"))
            Console.WriteLine("    operator/secret : allowed=" & good.Allowed.ToString() &
                " principal=" & Convert.ToString(good.Principal))
            Dim bad As PlccomMqttBrokerAccessDecision = passwords.ValidateConnect(
                ConnectContext("panel-2", "operator", "wrong"))
            Console.WriteLine("    operator/wrong  : allowed=" & bad.Allowed.ToString() &
                " reason=" & bad.DeniedReason.ToString())
            Dim unknown As PlccomMqttBrokerAccessDecision = passwords.ValidateConnect(
                ConnectContext("panel-3", "intruder", "x"))
            Console.WriteLine("    intruder/x      : allowed=" & unknown.Allowed.ToString() &
                " reason=" & unknown.DeniedReason.ToString())

            ' -- Step 3: enhanced authentication decisions --------------------
            Console.WriteLine()
            Console.WriteLine("  MQTT 5 enhanced authentication (method '" & AuthMethod & "'):")
            Dim tokenOk As PlccomMqttBrokerEnhancedAuthResult = tokens.OnConnect(
                AuthContext(AuthMethod, "token-123"))
            Console.WriteLine("    correct token   : success=" & tokenOk.IsSuccess.ToString())
            Dim tokenBad As PlccomMqttBrokerEnhancedAuthResult = tokens.OnConnect(
                AuthContext(AuthMethod, "nope"))
            Console.WriteLine("    wrong token     : success=" & tokenBad.IsSuccess.ToString() &
                " reason=" & tokenBad.DeniedReason.ToString())
            Dim wrongMethod As PlccomMqttBrokerEnhancedAuthResult = tokens.OnConnect(
                AuthContext("some.other.method", "token-123"))
            Console.WriteLine("    wrong method    : badMethod=" & wrongMethod.IsBadAuthenticationMethod.ToString())

            ' -- Step 4: certificate / mTLS note ------------------------------
            ' Certificate authentication is configured on the TLS listener, not
            ' here: the listener requests a client certificate and validates it
            ' through its TLS options. See Broker Workshop 13 for starting TLS
            ' listeners and providing the server certificate; the same TLS options
            ' carry the client-certificate validation for mTLS.
            Console.WriteLine()
            Console.WriteLine("  Certificate / mTLS: configured on the TLS listener (see Broker Workshop 13).")
            Console.WriteLine()
            Console.WriteLine("  Success: username/password and enhanced authentication decisions are shown.")
        Finally
            broker.Stop()
            Console.WriteLine("  Broker stopped.")
        End Try
    End Sub

    Private Function ConnectContext(clientId As String, userName As String,
        password As String) As PlccomMqttBrokerConnectContext
        Dim passwordBytes As Byte() = If(password Is Nothing, Nothing, Encoding.UTF8.GetBytes(password))
        Return New PlccomMqttBrokerConnectContext(PlccomMqttBrokerProtocolVersion.Mqtt50,
            New IPEndPoint(IPAddress.Loopback, 1883), clientId, clientId, True, 30,
            userName, passwordBytes, passwordBytes IsNot Nothing, Nothing, 0, False)
    End Function

    Private Function AuthContext(method As String, data As String) As PlccomMqttBrokerEnhancedAuthContext
        Return New PlccomMqttBrokerEnhancedAuthContext(PlccomMqttBrokerProtocolVersion.Mqtt50,
            New IPEndPoint(IPAddress.Loopback, 1883), "auth-client", "auth-client",
            "operator", Nothing, method, Encoding.UTF8.GetBytes(data), 0)
    End Function

    ''' <summary>
    ''' A tiny username/password policy. It authenticates known accounts and denies
    ''' everything else. Passwords are compared and then cleared, never logged.
    ''' </summary>
    Private NotInheritable Class WorkshopPasswordValidator
        Implements IPlccomMqttBrokerAccessValidator

        Public Function ValidateConnect(context As PlccomMqttBrokerConnectContext) As PlccomMqttBrokerAccessDecision _
            Implements IPlccomMqttBrokerAccessValidator.ValidateConnect
            Dim password As Byte() = context.Password
            Dim ok As Boolean = context.UserName = "operator" AndAlso
                password IsNot Nothing AndAlso
                password.SequenceEqual(Encoding.UTF8.GetBytes("secret"))
            If password IsNot Nothing Then
                Array.Clear(password, 0, password.Length)
            End If
            If ok Then
                Return PlccomMqttBrokerAccessDecision.Allow("role=operator")
            End If
            Return PlccomMqttBrokerAccessDecision.Deny(
                PlccomMqttBrokerAccessDeniedReason.BadUserNameOrPassword,
                "Unknown user or wrong password.")
        End Function

        Public Function ValidatePublish(context As PlccomMqttBrokerPublishContext) As PlccomMqttBrokerAccessDecision _
            Implements IPlccomMqttBrokerAccessValidator.ValidatePublish
            Return PlccomMqttBrokerAccessDecision.Allow(context.Principal)
        End Function

        Public Function ValidateSubscribe(context As PlccomMqttBrokerSubscriptionContext) As PlccomMqttBrokerAccessDecision _
            Implements IPlccomMqttBrokerAccessValidator.ValidateSubscribe
            Return PlccomMqttBrokerAccessDecision.Allow(context.Principal)
        End Function

        Public Function ValidateUnsubscribe(context As PlccomMqttBrokerSubscriptionContext) As PlccomMqttBrokerAccessDecision _
            Implements IPlccomMqttBrokerAccessValidator.ValidateUnsubscribe
            Return PlccomMqttBrokerAccessDecision.Allow(context.Principal)
        End Function
    End Class

    ''' <summary>
    ''' A tiny MQTT 5 enhanced authenticator that accepts one shared token. Real
    ''' implementations would verify a signed token or call an identity service.
    ''' </summary>
    Private NotInheritable Class WorkshopTokenAuthenticator
        Implements IPlccomMqttBrokerEnhancedAuthenticator

        Private Shared ReadOnly ExpectedToken As Byte() = Encoding.UTF8.GetBytes("token-123")

        Public Function OnConnect(context As PlccomMqttBrokerEnhancedAuthContext) As PlccomMqttBrokerEnhancedAuthResult _
            Implements IPlccomMqttBrokerEnhancedAuthenticator.OnConnect
            If context.AuthenticationMethod <> AuthMethod Then
                Return PlccomMqttBrokerEnhancedAuthResult.BadAuthenticationMethod()
            End If
            Dim supplied As Byte() = context.AuthenticationData
            Dim ok As Boolean = supplied IsNot Nothing AndAlso supplied.SequenceEqual(ExpectedToken)
            If supplied IsNot Nothing Then
                Array.Clear(supplied, 0, supplied.Length)
            End If
            If ok Then
                Return PlccomMqttBrokerEnhancedAuthResult.Success()
            End If
            Return PlccomMqttBrokerEnhancedAuthResult.Deny(
                PlccomMqttBrokerAccessDeniedReason.BadUserNameOrPassword)
        End Function

        Public Function OnAuth(context As PlccomMqttBrokerEnhancedAuthContext) As PlccomMqttBrokerEnhancedAuthResult _
            Implements IPlccomMqttBrokerEnhancedAuthenticator.OnAuth
            ' Multi-step methods continue here; this single-step method reuses OnConnect.
            Return OnConnect(context)
        End Function
    End Class

End Module

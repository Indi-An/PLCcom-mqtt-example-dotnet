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
Imports PLCcom.Mqtt.Diagnostics

''' <summary>
''' Workshop 31 - Access Control (Security)
'''
''' <para>WHAT THIS WORKSHOP SHOWS<br/>
''' How the broker decides who may CONNECT and which topics may be published or
''' subscribed. This is the job of an application-owned access validator. Without
''' one the broker is fully open (allow-all); with one, your code authenticates
''' clients and authorizes topic operations. The recommended posture is
''' deny-by-default: allow only what you explicitly permit.</para>
'''
''' <para>WHEN YOU NEED THIS IN REAL APPLICATIONS<br/>
''' Every broker exposed beyond a fully trusted network. The validator is where
''' you integrate your user directory and topic-permission model without the MQTT
''' library imposing one fixed policy.</para>
'''
''' <para>MATCHING CLIENT<br/>
''' Pair with Client Workshop 11 (basic) or 41 (secure) to try it live: connect
''' with the wrong password and watch the denial, then with the right one.</para>
'''
''' <para>MQTT TERMS USED HERE<br/>
''' - Access validator     : the callback the broker asks for CONNECT / PUBLISH /
'''                          SUBSCRIBE / UNSUBSCRIBE decisions.<br/>
''' - Deny-by-default      : reject anything not explicitly allowed.<br/>
''' - Topic authorization  : allow or deny based on the topic (here a "plant/"
'''                          prefix and wildcards).<br/>
''' - Denied reason        : a structured reason such as BadUserNameOrPassword or
'''                          NotAuthorized returned to the client.<br/>
''' - Access-denied event  : a denied CONNECT is also reported as a WARNING
'''                          diagnostic that never contains the password.</para>
'''
''' <para>EXPECTED RESULT<br/>
''' The validator allows the operator with the correct password on plant topics,
''' and denies a wrong password and an unauthorized topic with a clear reason.</para>
''' </summary>
Public Module _31_AccessControl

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

    ''' <summary>Opens the console and runs the workshop.</summary>
    Public Sub Main()
        Console.OutputEncoding = System.Text.Encoding.UTF8
        Console.WriteLine("PLCcom MQTT Broker Workshop 31 - Access Control")
        Console.WriteLine()
        Try
            Start()
        Catch ex As Exception
            Console.WriteLine()
            Console.WriteLine("  The access-control scenario failed.")
            Console.WriteLine("  Technical detail: " & ex.Message)
        Finally
            Console.WriteLine()
            Console.Write("  Press ENTER to exit...")
            Console.ReadLine()
        End Try
    End Sub

    ''' <summary>Installs an access validator and shows its allow/deny decisions.</summary>
    Public Sub Start()
        Console.WriteLine("╔════════════════════════════════════════════════════════════════════════════╗")
        Console.WriteLine("║  What this workshop demonstrates                                           ║")
        Console.WriteLine("║                                                                            ║")
        Console.WriteLine("║  Access control: your code decides who may CONNECT, PUBLISH, SUBSCRIBE and ║")
        Console.WriteLine("║  UNSUBSCRIBE, via an application-owned access validator.                   ║")
        Console.WriteLine("║                                                                            ║")
        Console.WriteLine("║  With no validator the broker is open (allow-all). A validator lets you    ║")
        Console.WriteLine("║  authenticate users and authorize topics - prefer deny-by-default.         ║")
        Console.WriteLine("║  Denied CONNECTs are also reported as a WARNING diagnostic - never         ║")
        Console.WriteLine("║  containing the password.                                                  ║")
        Console.WriteLine("║                                                                            ║")
        Console.WriteLine("║  Pair with Client Workshop 11 / 41 to try it live.                         ║")
        Console.WriteLine("║                                                                            ║")
        Console.WriteLine("║  Expected result: allowed operations pass; wrong password and unauthorized ║")
        Console.WriteLine("║  topics are denied with a clear reason.                                    ║")
        Console.WriteLine("╚════════════════════════════════════════════════════════════════════════════╝")
        Console.WriteLine()

        ' -- Step 1: start the broker with the validator and diagnostics ------
        ' WithAccessValidator(...) installs the policy below. The diagnostic
        ' listener prints denials the broker reports for real network clients;
        ' the level Warning keeps the log quiet but still shows access denials.
        Dim validator As New WorkshopAccessValidator()
        Dim broker As PlccomMqttBroker = New PlccomMqttBrokerBuilder().WithLicense(LicenseUser, LicenseSerial).
            WithTcpPort(1883). ' standard MQTT port
            WithAccessValidator(validator).
            WithDiagnosticLevel(PlccomMqttDiagnosticLevel.Warning).
            WithDiagnosticListener(New ConsoleDiagnosticListener()).
            Start()
        Try
            Console.WriteLine("  Broker running on mqtt://127.0.0.1:" & broker.BoundListeners(0).Port.ToString() &
                " with an application access validator.")
            Console.WriteLine("  Connect a client with the wrong password to see a logged denial.")
            Console.WriteLine()

            ' -- Step 2: show the decisions the broker will make ---------------
            ' The broker calls the validator with a context for every real client
            ' operation. To make the policy visible and deterministic here, we ask
            ' the validator the same questions with representative contexts - these
            ' are exactly the contexts the broker builds for a real client.
            Console.WriteLine("  Decisions the validator returns:")

            Dim connectOk As PlccomMqttBrokerAccessDecision = validator.ValidateConnect(
                ConnectContext("operator-panel", "operator", "secret"))
            Console.WriteLine("    CONNECT operator/secret     : allowed=" & connectOk.Allowed.ToString() &
                " principal=" & Convert.ToString(connectOk.Principal))

            Dim connectBad As PlccomMqttBrokerAccessDecision = validator.ValidateConnect(
                ConnectContext("operator-panel", "operator", "wrong-password"))
            Console.WriteLine("    CONNECT operator/wrong      : allowed=" & connectBad.Allowed.ToString() &
                " reason=" & connectBad.DeniedReason.ToString())

            Dim publishOk As PlccomMqttBrokerAccessDecision = validator.ValidatePublish(
                PublishContext("operator-panel", connectOk.Principal, "plant/line1/command"))
            Console.WriteLine("    PUBLISH plant/line1/command : allowed=" & publishOk.Allowed.ToString())

            Dim publishBad As PlccomMqttBrokerAccessDecision = validator.ValidatePublish(
                PublishContext("operator-panel", connectOk.Principal, "billing/invoices"))
            Console.WriteLine("    PUBLISH billing/invoices    : allowed=" & publishBad.Allowed.ToString() &
                " reason=" & publishBad.DeniedReason.ToString())

            Dim subscribeOk As PlccomMqttBrokerAccessDecision = validator.ValidateSubscribe(
                SubscribeContext("operator-panel", connectOk.Principal, "plant/line1/#"))
            Console.WriteLine("    SUBSCRIBE plant/line1/#     : allowed=" & subscribeOk.Allowed.ToString())

            Console.WriteLine()
            Console.WriteLine("  Success: the validator enforces authentication and topic authorization.")
        Finally
            broker.Stop()
            Console.WriteLine("  Broker stopped.")
        End Try
    End Sub

    ' ---------------------------------------------------------------------------
    ' Helpers that build the same context objects the broker passes to the
    ' validator for a real client operation. Kept in this module so the demo is
    ' deterministic; a live client produces the identical decisions.
    ' ---------------------------------------------------------------------------

    Private Function ConnectContext(clientId As String, userName As String,
        password As String) As PlccomMqttBrokerConnectContext
        Dim passwordBytes As Byte() = If(password Is Nothing, Nothing, Encoding.UTF8.GetBytes(password))
        Return New PlccomMqttBrokerConnectContext(PlccomMqttBrokerProtocolVersion.Mqtt50,
            New IPEndPoint(IPAddress.Loopback, 1883), clientId, clientId, True, 30,
            userName, passwordBytes, passwordBytes IsNot Nothing, Nothing, 0, False)
    End Function

    Private Function PublishContext(clientId As String, principal As Object,
        topicName As String) As PlccomMqttBrokerPublishContext
        Return New PlccomMqttBrokerPublishContext(PlccomMqttBrokerProtocolVersion.Mqtt50,
            New IPEndPoint(IPAddress.Loopback, 1883), clientId, principal, topicName,
            PlccomMqttBrokerQualityOfService.AtLeastOnce, False,
            Encoding.UTF8.GetBytes("value"))
    End Function

    Private Function SubscribeContext(clientId As String, principal As Object,
        topicFilter As String) As PlccomMqttBrokerSubscriptionContext
        Return New PlccomMqttBrokerSubscriptionContext(PlccomMqttBrokerProtocolVersion.Mqtt50,
            New IPEndPoint(IPAddress.Loopback, 1883), clientId, principal, 1, topicFilter,
            PlccomMqttBrokerQualityOfService.AtLeastOnce)
    End Function

    ''' <summary>
    ''' A small deny-by-default access policy. It authenticates one operator and
    ''' authorizes only the "plant/" topic branch. Everything else is denied.
    ''' </summary>
    Private NotInheritable Class WorkshopAccessValidator
        Implements IPlccomMqttBrokerAccessValidator

        Public Function ValidateConnect(context As PlccomMqttBrokerConnectContext) As PlccomMqttBrokerAccessDecision _
            Implements IPlccomMqttBrokerAccessValidator.ValidateConnect
            Dim password As Byte() = context.Password
            Dim validOperator As Boolean = context.UserName = "operator" AndAlso
                password IsNot Nothing AndAlso
                password.SequenceEqual(Encoding.UTF8.GetBytes("secret"))
            ' Clear the password bytes as soon as the check is done.
            If password IsNot Nothing Then
                Array.Clear(password, 0, password.Length)
            End If
            If validOperator Then
                Return PlccomMqttBrokerAccessDecision.Allow("role=operator")
            End If
            Return PlccomMqttBrokerAccessDecision.Deny(
                PlccomMqttBrokerAccessDeniedReason.BadUserNameOrPassword,
                "Only the operator account is accepted in this workshop.")
        End Function

        Public Function ValidatePublish(context As PlccomMqttBrokerPublishContext) As PlccomMqttBrokerAccessDecision _
            Implements IPlccomMqttBrokerAccessValidator.ValidatePublish
            If Object.Equals(context.Principal, "role=operator") AndAlso
                context.TopicName.StartsWith("plant/", StringComparison.Ordinal) Then
                Return PlccomMqttBrokerAccessDecision.Allow(context.Principal)
            End If
            Return PlccomMqttBrokerAccessDecision.Deny(
                PlccomMqttBrokerAccessDeniedReason.NotAuthorized,
                "Only operators may publish to plant/ topics.")
        End Function

        Public Function ValidateSubscribe(context As PlccomMqttBrokerSubscriptionContext) As PlccomMqttBrokerAccessDecision _
            Implements IPlccomMqttBrokerAccessValidator.ValidateSubscribe
            ' Topic filters may use wildcards; we allow the whole plant/ branch.
            If context.TopicFilter.StartsWith("plant/", StringComparison.Ordinal) Then
                Return PlccomMqttBrokerAccessDecision.Allow(context.Principal)
            End If
            Return PlccomMqttBrokerAccessDecision.Deny(
                PlccomMqttBrokerAccessDeniedReason.NotAuthorized,
                "This workshop only allows plant/ subscriptions.")
        End Function

        Public Function ValidateUnsubscribe(context As PlccomMqttBrokerSubscriptionContext) As PlccomMqttBrokerAccessDecision _
            Implements IPlccomMqttBrokerAccessValidator.ValidateUnsubscribe
            ' Unsubscribing is harmless here, so it is always allowed.
            Return PlccomMqttBrokerAccessDecision.Allow(context.Principal)
        End Function
    End Class

    ''' <summary>Prints structured diagnostic events (e.g. access denials).</summary>
    Private NotInheritable Class ConsoleDiagnosticListener
        Implements IPlccomMqttDiagnosticListener

        Public Sub OnDiagnosticEvent(diagnosticEvent As PlccomMqttDiagnosticEvent) Implements IPlccomMqttDiagnosticListener.OnDiagnosticEvent
            Console.WriteLine("    [diagnostic] " & diagnosticEvent.Severity.ToString() &
                " " & diagnosticEvent.Code & " : " & diagnosticEvent.Message)
        End Sub
    End Class

End Module

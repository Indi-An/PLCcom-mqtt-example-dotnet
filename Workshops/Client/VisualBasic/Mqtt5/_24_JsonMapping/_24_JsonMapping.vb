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
Imports PLCcom.Mqtt.Client

''' <summary>
''' Workshop 24 - JSON Mapping (MQTT 5)
'''
''' <para>WHAT THIS WORKSHOP SHOWS<br/>
''' How to send a .NET object as a JSON payload and read it back as the same
''' type. MQTT itself only transports bytes; PublishJson(...) serializes an
''' object to UTF-8 JSON and marks it as application/json, and GetPayloadJson(...)
''' turns the received payload back into a .NET object. Topic, QoS and MQTT 5
''' metadata stay fully visible - only the payload conversion is done for you.</para>
'''
''' <para>WHEN YOU NEED THIS IN REAL APPLICATIONS<br/>
''' Almost every real application sends structured data (a measurement record, a
''' command with parameters, a status object). JSON keeps that data readable and
''' interoperable with any MQTT peer, while this convenience keeps the .NET side
''' free of manual serialization boilerplate.</para>
'''
''' <para>BROKER FOR THIS WORKSHOP<br/>
''' This client workshop needs a running MQTT 5 broker. Start Broker Workshop 11
''' (First Broker) first, or point BrokerEndpoint below at any MQTT 5 broker of
''' your choice (for example a local Mosquitto). No broker is embedded here, so
''' a client-only PLCcom license is enough. Override with
''' PLCCOM_MQTT_WORKSHOP_ENDPOINT=mqtt://host:port .</para>
'''
''' <para>MQTT TERMS USED HERE<br/>
''' - JSON payload  : the message body is JSON text; MQTT does not care about the
'''                   format, it only carries the bytes.<br/>
''' - Content Type  : PublishJson(...) sets application/json so any receiver can
'''                   recognize the format without parsing the topic name.<br/>
''' - Payload Format: the payload is marked as UTF-8 text.</para>
'''
''' <para>EXPECTED RESULT<br/>
''' The MotorState object that is published arrives as an equal MotorState object
''' on the receiving side, and the Content Type reads application/json.</para>
''' </summary>
Public Module _24_JsonMapping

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
    ' Start Broker Workshop 11, or change this to any MQTT 5 broker you like.
    ' The scheme must be mqtt:// / mqtts:// / ws:// / wss:// - not tcp:// .
    Private Const BrokerEndpoint As String = "mqtt://localhost:1883"
    ' =========================================================================

    Private Const Topic As String = "plccom/workshop/24/motor-state"

    ''' <summary>Opens the console and runs the workshop.</summary>
    Public Sub Main()
        Console.OutputEncoding = System.Text.Encoding.UTF8
        Console.WriteLine("PLCcom MQTT Workshop 24 - JSON Mapping")
        Console.WriteLine()
        Try
            Start()
        Catch ex As Exception
            Console.WriteLine()
            Console.WriteLine("  This workshop needs a running MQTT 5 broker at " & ResolveBrokerEndpoint() & ".")
            Console.WriteLine("  Start Broker Workshop 11 (or a local Mosquitto) and run again.")
            Console.WriteLine("  Technical detail: " & ex.Message)
        Finally
            Console.WriteLine()
            Console.Write("  Press ENTER to exit...")
            Console.ReadLine()
        End Try
    End Sub

    ''' <summary>Publishes a .NET object as JSON and reads it back as the same type.</summary>
    Public Sub Start()
        Console.WriteLine("╔════════════════════════════════════════════════════════════════════════════╗")
        Console.WriteLine("║  What this workshop demonstrates                                           ║")
        Console.WriteLine("║                                                                            ║")
        Console.WriteLine("║  JSON mapping - a convenience for sending .NET objects as JSON payloads.   ║")
        Console.WriteLine("║                                                                            ║")
        Console.WriteLine("║  MQTT itself only transports bytes. PublishJson(...) serializes a .NET     ║")
        Console.WriteLine("║  object to UTF-8 JSON and marks it as application/json; the receiver turns ║")
        Console.WriteLine("║  the payload back into the same type with GetPayloadJson(...).             ║")
        Console.WriteLine("║                                                                            ║")
        Console.WriteLine("║  The topic, QoS and MQTT 5 metadata stay fully visible - only the payload  ║")
        Console.WriteLine("║  conversion is done for you.                                               ║")
        Console.WriteLine("║                                                                            ║")
        Console.WriteLine("║  Expected result: the object that is published arrives as an equal object. ║")
        Console.WriteLine("╚════════════════════════════════════════════════════════════════════════════╝")
        Console.WriteLine()

        Console.WriteLine("  Broker endpoint : " & ResolveBrokerEndpoint())
        Console.WriteLine()

        Dim client As PlccomMqttClient = New PlccomMqttClientBuilder().WithLicense(LicenseUser, LicenseSerial).
            WithIdentifier("plccom-workshop-24").
            WithEndpoint(ResolveBrokerEndpoint()).
            UseMqtt5().
            WithKeepAliveSeconds(30).
            Build()

        Try
            ' -- Step 1: connect and subscribe --------------------------------
            Dim connectResult As PlccomMqttConnectResult = client.Connect()
            If Not connectResult.IsGood Then
                Throw New InvalidOperationException("CONNECT failed: " &
                    connectResult.Quality.ToString() & " - " & connectResult.Message)
            End If
            Dim subscribeResult As PlccomMqttSubscribeResult = client.CreateSubscribeBuilder(Topic).WithQos1().Send()
            If Not subscribeResult.IsGood Then
                Throw New InvalidOperationException("SUBSCRIBE failed: " &
                    subscribeResult.Quality.ToString() & " - " & subscribeResult.Message)
            End If

            ' -- Step 2: publish a .NET object as JSON ------------------------
            ' PublishJson(...) serializes the object with System.Text.Json and
            ' sets Content Type application/json for us. No manual ToString or
            ' byte handling is needed.
            Dim sent As New MotorState("Motor A", True, 1480)
            Console.WriteLine("  Publishing object as JSON: " & sent.ToString())
            Dim publishResult As PlccomMqttPublishResult = client.PublishJson(Topic, sent)
            If Not publishResult.IsGood Then
                Throw New InvalidOperationException("PUBLISH failed: " &
                    publishResult.Quality.ToString() & " - " & publishResult.Message)
            End If

            ' -- Step 3: receive and deserialize back into the same type ------
            Dim received As PlccomMqttMessage = client.Receive(3000)
            If received Is Nothing Then
                Throw New InvalidOperationException("The JSON message was not received in time.")
            End If
            Dim back As MotorState = received.GetPayloadJson(Of MotorState)()

            Console.WriteLine()
            Console.WriteLine("    content type  : " & received.ContentType)
            Console.WriteLine("    raw JSON bytes: " & received.GetPayloadText())
            Console.WriteLine("    as object     : " & back.ToString())
            Console.WriteLine()
            Console.WriteLine("  Success: the published object was received as an equal .NET object.")
        Finally
            client.Dispose()
        End Try
    End Sub

    ' Small private helper, kept inside this same workshop module on purpose: it
    ' only resolves the broker endpoint (constant, or an optional environment
    ' variable override for automation). It carries no MQTT learning logic.
    Private Function ResolveBrokerEndpoint() As String
        Return If(Environment.GetEnvironmentVariable("PLCCOM_MQTT_WORKSHOP_ENDPOINT"), BrokerEndpoint)
    End Function

    ''' <summary>
    ''' A tiny data-transfer type used only to demonstrate JSON mapping. It is a
    ''' plain .NET class with properties; System.Text.Json serializes and restores it.
    ''' </summary>
    Private NotInheritable Class MotorState
        Public Sub New(name As String, running As Boolean, rpm As Integer)
            Me.Name = name
            Me.Running = running
            Me.Rpm = rpm
        End Sub

        Public ReadOnly Property Name As String
        Public ReadOnly Property Running As Boolean
        Public ReadOnly Property Rpm As Integer

        Public Overrides Function ToString() As String
            Return $"MotorState {{ Name = {Name}, Running = {Running}, Rpm = {Rpm} }}"
        End Function
    End Class

End Module

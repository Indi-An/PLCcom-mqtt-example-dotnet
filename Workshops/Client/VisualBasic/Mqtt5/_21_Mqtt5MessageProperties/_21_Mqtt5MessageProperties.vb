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
''' Workshop 21 - MQTT 5 Message Properties (MQTT 5)
'''
''' <para>WHAT THIS WORKSHOP SHOWS<br/>
''' How to attach and read MQTT 5 message properties: metadata that travels next
''' to the payload so a receiver can understand the bytes without a private
''' agreement. It covers Content Type, Payload Format Indicator, User Properties
''' and Message Expiry, and it explains Topic Alias.</para>
'''
''' <para>WHEN YOU NEED THIS IN REAL APPLICATIONS<br/>
''' Whenever a payload needs meaning beyond raw bytes: telling a receiver that a
''' body is JSON, tagging a message with an application key/value, or letting the
''' broker drop stale messages for offline subscribers after a time limit.</para>
'''
''' <para>BROKER FOR THIS WORKSHOP<br/>
''' This client workshop needs a running MQTT broker that speaks MQTT 5. Start
''' Broker Workshop 11 (First Broker) first, or point BrokerEndpoint below at
''' any MQTT 5 broker of your choice (for example a local Mosquitto). No broker
''' is embedded here, so a client-only PLCcom license is enough. Override with
''' PLCCOM_MQTT_WORKSHOP_ENDPOINT=mqtt://host:port .</para>
'''
''' <para>MQTT TERMS USED HERE<br/>
''' - Content Type            : an IANA media type such as application/json that
'''                             describes the payload format.<br/>
''' - Payload Format Indicator: marks the payload as UTF-8 text (true) or as
'''                             unspecified binary data (false).<br/>
''' - User Properties         : application-defined key/value pairs. The broker
'''                             forwards them unchanged and never interprets them.<br/>
''' - Message Expiry Interval : how long the broker may keep the message for an
'''                             offline subscriber before discarding it.<br/>
''' - Topic Alias             : an MQTT 5 optimization that replaces a long topic
'''                             string with a small integer for repeated publishes
'''                             on the same connection, saving bandwidth. The SDK
'''                             negotiates and applies aliases transparently; you
'''                             only enable inbound aliases with
'''                             WithTopicAliasMaximum(...).</para>
'''
''' <para>EXPECTED RESULT<br/>
''' The received message shows the Content Type, Payload Format, Message Expiry
''' and User Properties exactly as they were published.</para>
''' </summary>
Public Module _21_Mqtt5MessageProperties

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

    Private Const Topic As String = "plccom/workshop/21/telemetry"

    ''' <summary>Opens the console and runs the workshop.</summary>
    Public Sub Main()
        Console.OutputEncoding = System.Text.Encoding.UTF8
        Console.WriteLine("PLCcom MQTT Workshop 21 - MQTT 5 Message Properties")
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

    ''' <summary>Executes the MQTT 5 message-property flow.</summary>
    Public Sub Start()
        Console.WriteLine("╔════════════════════════════════════════════════════════════════════════════╗")
        Console.WriteLine("║  What this workshop demonstrates                                           ║")
        Console.WriteLine("║                                                                            ║")
        Console.WriteLine("║  MQTT 5 message properties: metadata that travels next to the payload      ║")
        Console.WriteLine("║  so a receiver understands the bytes without a private convention.         ║")
        Console.WriteLine("║                                                                            ║")
        Console.WriteLine("║  Content Type   : a media type such as application/json.                   ║")
        Console.WriteLine("║  Payload Format : marks the payload as UTF-8 text or raw bytes.            ║")
        Console.WriteLine("║  User Properties: free key/value pairs the broker forwards unchanged.      ║")
        Console.WriteLine("║  Message Expiry : how long the broker may keep the message for offline     ║")
        Console.WriteLine("║                   subscribers before discarding it.                        ║")
        Console.WriteLine("║  Topic Alias    : replace a long topic with a short number to save         ║")
        Console.WriteLine("║                   bandwidth on repeated publishes.                         ║")
        Console.WriteLine("║                                                                            ║")
        Console.WriteLine("║  Expected result: the received message shows every property that was set.  ║")
        Console.WriteLine("╚════════════════════════════════════════════════════════════════════════════╝")
        Console.WriteLine()

        Console.WriteLine("  Broker endpoint : " & ResolveBrokerEndpoint())
        Console.WriteLine()

        ' -- Step 1: connect an MQTT 5 client ---------------------------------
        ' UseMqtt5() is required: all properties below exist only in MQTT 5.
        ' WithTopicAliasMaximum(8) tells the broker this client accepts up to 8
        ' inbound Topic Aliases; outbound aliases are negotiated automatically.
        Dim client As PlccomMqttClient = New PlccomMqttClientBuilder().WithLicense(LicenseUser, LicenseSerial).
            WithIdentifier("plccom-workshop-21").
            WithEndpoint(ResolveBrokerEndpoint()).
            UseMqtt5().
            WithTopicAliasMaximum(8).
            WithKeepAliveSeconds(30).
            Build()

        Try
            Console.WriteLine("  Connecting ...")
            Dim connectResult As PlccomMqttConnectResult = client.Connect()
            If Not connectResult.IsGood Then
                Throw New InvalidOperationException("CONNECT failed: " &
                    connectResult.Quality.ToString() & " - " & connectResult.Message)
            End If
            Console.WriteLine("  Connected. Negotiated protocol: " &
                connectResult.NegotiatedProtocolVersion.ToString())

            ' -- Step 2: subscribe --------------------------------------------
            Dim subscribeResult As PlccomMqttSubscribeResult = client.CreateSubscribeBuilder(Topic).WithQos1().Send()
            If Not subscribeResult.IsGood Then
                Throw New InvalidOperationException("SUBSCRIBE failed: " &
                    subscribeResult.Quality.ToString() & " - " & subscribeResult.Message)
            End If

            ' -- Step 3: publish one message rich with MQTT 5 properties ------
            ' The payload is ordinary JSON text. The properties describe it so a
            ' receiver (or a generic MQTT tool) understands it without guessing.
            Console.WriteLine("  Publishing a message with MQTT 5 properties ...")
            Dim publishResult As PlccomMqttPublishResult = client.CreatePublishBuilder(Topic, "{""temperature"":22.4}").
                WithQos1().
                WithContentType("application/json").   ' what the payload is
                WithPayloadFormatUtf8().               ' it is UTF-8 text, not binary
                WithMessageExpirySeconds(30).          ' broker may drop it after 30 s
                AddUserProperty("unit", "celsius").    ' application metadata ...
                AddUserProperty("source", "sensor-A"). ' ... may be repeated
                Send()
            If Not publishResult.IsGood Then
                Throw New InvalidOperationException("PUBLISH failed: " &
                    publishResult.Quality.ToString() & " - " & publishResult.Message)
            End If

            ' -- Step 4: receive and read every property back -----------------
            Console.WriteLine("  Receiving and reading the properties back:")
            Dim received As PlccomMqttMessage = client.Receive(3000)
            If received Is Nothing Then
                Throw New InvalidOperationException("The MQTT 5 message was not received in time.")
            End If
            Console.WriteLine("    payload          : " & received.GetPayloadText())
            Console.WriteLine("    content type     : " & received.ContentType)
            Console.WriteLine("    payload is UTF-8 : " & received.PayloadFormatUtf8.ToString())
            Console.WriteLine("    message expiry s : " & received.MessageExpiryIntervalSeconds.ToString())
            Console.WriteLine("    user properties  :")
            For Each [property] As PlccomMqttUserProperty In received.UserProperties
                Console.WriteLine("        " & [property].Name & " = " & [property].Value)
            Next

            ' -- Step 5: Topic Alias note -------------------------------------
            ' Topic Alias is a bandwidth optimization for repeated publishes on
            ' the same connection: after the first full topic, the SDK may send a
            ' short alias number instead of the long topic string. It is applied
            ' transparently by the SDK when the broker advertises support, so
            ' there is no extra code to write - only WithTopicAliasMaximum(...)
            ' above to accept inbound aliases. The two publishes below benefit.
            Console.WriteLine()
            Console.WriteLine("  Publishing twice to a long topic (Topic Alias may compress the repeat):")
            Const longTopic As String = "plccom/workshop/21/site/hall-3/line-7/station-42/sensor/temperature"
            client.CreateSubscribeBuilder(longTopic).WithQos1().Send()
            client.CreatePublishBuilder(longTopic, "22.5").WithQos1().WithPayloadFormatUtf8().Send()
            client.CreatePublishBuilder(longTopic, "22.6").WithQos1().WithPayloadFormatUtf8().Send()
            For i As Integer = 0 To 1
                Dim repeat As PlccomMqttMessage = client.Receive(3000)
                If repeat IsNot Nothing Then
                    Console.WriteLine("    received on long topic: " & repeat.GetPayloadText())
                End If
            Next

            Console.WriteLine()
            Console.WriteLine("  Success: all MQTT 5 properties were transported and read back.")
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

End Module

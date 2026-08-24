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
''' Workshop 22 - MQTT 5 Subscription Options (MQTT 5)
'''
''' <para>WHAT THIS WORKSHOP SHOWS<br/>
''' The MQTT 5 options that are chosen at SUBSCRIBE time and change what a
''' subscriber receives: Subscription Identifier, No Local, Retain As Published
''' and (explained in comments) Retain Handling. These options let applications
''' build clean event flows without inventing custom fields inside the payload.</para>
'''
''' <para>WHEN YOU NEED THIS IN REAL APPLICATIONS<br/>
''' No Local avoids feedback loops when one client both publishes and subscribes
''' on related topics. Subscription Identifiers help a client with several
''' overlapping subscriptions know which one caused a message. Retain As
''' Published lets a receiver tell remembered state from live updates.</para>
'''
''' <para>BROKER FOR THIS WORKSHOP<br/>
''' This client workshop needs a running MQTT 5 broker. Start Broker Workshop 11
''' (First Broker) first, or point BrokerEndpoint below at any MQTT 5 broker of
''' your choice (for example a local Mosquitto). No broker is embedded here, so
''' a client-only PLCcom license is enough. Override with
''' PLCCOM_MQTT_WORKSHOP_ENDPOINT=mqtt://host:port .</para>
'''
''' <para>MQTT TERMS USED HERE<br/>
''' - Subscription Identifier : an integer the subscriber assigns to a
'''                             subscription. The broker echoes it on every
'''                             message delivered because of that subscription.<br/>
''' - No Local                : the broker does not deliver a client its own
'''                             publications through that subscription.<br/>
''' - Retain As Published     : the broker keeps the retain flag exactly as the
'''                             publisher set it, instead of clearing it on live
'''                             delivery.<br/>
''' - Retain Handling         : controls whether retained messages are replayed
'''                             when the subscription is created
'''                             (WithRetainHandlingSendAtSubscribe / ...IfNew /
'''                             WithRetainHandlingDoNotSend).</para>
'''
''' <para>HOW THIS WORKSHOP IS WRITTEN<br/>
''' The three parts run one after another, top-to-bottom inside Start(). Every
''' client is built and connected where it is used, and every SUBSCRIBE/PUBLISH
''' result is checked in place with a visible IsGood test - nothing important
''' is tucked away in a helper method.</para>
'''
''' <para>EXPECTED RESULT<br/>
''' The console shows the Subscription Identifier echoed back, a self-message
''' suppressed by No Local while another client's message still arrives, and the
''' retain flag preserved only for the Retain-As-Published subscriber.</para>
''' </summary>
Public Module _22_Mqtt5SubscriptionOptions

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

    ''' <summary>Opens the console and runs the workshop.</summary>
    Public Sub Main()
        Console.OutputEncoding = System.Text.Encoding.UTF8
        Console.WriteLine("PLCcom MQTT Workshop 22 - MQTT 5 Subscription Options")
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

    ''' <summary>Executes the MQTT 5 subscription-option flow.</summary>
    Public Sub Start()
        Console.WriteLine("╔════════════════════════════════════════════════════════════════════════════╗")
        Console.WriteLine("║  What this workshop demonstrates                                           ║")
        Console.WriteLine("║                                                                            ║")
        Console.WriteLine("║  MQTT 5 subscription options - flags chosen when you SUBSCRIBE.            ║")
        Console.WriteLine("║                                                                            ║")
        Console.WriteLine("║  Subscription Identifier: a number the broker echoes on every message      ║")
        Console.WriteLine("║                           that matched this subscription.                  ║")
        Console.WriteLine("║  No Local               : do not deliver a client its own publications.    ║")
        Console.WriteLine("║  Retain As Published    : keep the retain flag exactly as the publisher    ║")
        Console.WriteLine("║                           set it, instead of clearing it.                  ║")
        Console.WriteLine("║  Retain Handling        : control whether retained messages are replayed   ║")
        Console.WriteLine("║                           at subscribe time (explained in comments).       ║")
        Console.WriteLine("║                                                                            ║")
        Console.WriteLine("║  Expected result: each option changes what the subscriber receives, and    ║")
        Console.WriteLine("║  the console shows the difference.                                         ║")
        Console.WriteLine("╚════════════════════════════════════════════════════════════════════════════╝")
        Console.WriteLine()

        Console.WriteLine("  Broker endpoint : " & ResolveBrokerEndpoint())
        Console.WriteLine()

        ' =====================================================================
        ' Part A: Subscription Identifier
        ' =====================================================================
        Console.WriteLine("  === Part A: Subscription Identifier ===")
        Const subIdTopic As String = "plccom/workshop/22/subid"

        ' Build and connect one MQTT 5 client for this part.
        Dim subIdClient As PlccomMqttClient = New PlccomMqttClientBuilder().WithLicense(LicenseUser, LicenseSerial).
            WithIdentifier("plccom-workshop-22-subid").
            WithEndpoint(ResolveBrokerEndpoint()).
            UseMqtt5().
            WithKeepAliveSeconds(30).
            Build()
        Try
            Dim subIdConnect As PlccomMqttConnectResult = subIdClient.Connect()
            If Not subIdConnect.IsGood Then
                Throw New InvalidOperationException("CONNECT (subid client) failed: " &
                    subIdConnect.Quality.ToString() & " - " & subIdConnect.Message)
            End If

            ' The identifier 77 is our own label for this subscription. The broker
            ' attaches it to every message delivered because of this subscribe.
            Dim subIdSubscribe As PlccomMqttSubscribeResult = subIdClient.CreateSubscribeBuilder(subIdTopic).
                WithQos1().
                WithSubscriptionIdentifier(77).
                Send()
            If Not subIdSubscribe.IsGood Then
                Throw New InvalidOperationException("SUBSCRIBE (subid) failed: " &
                    subIdSubscribe.Quality.ToString() & " - " & subIdSubscribe.Message)
            End If

            Dim subIdPublish As PlccomMqttPublishResult = subIdClient.CreatePublishBuilder(subIdTopic, "hello").WithQos1().Send()
            If Not subIdPublish.IsGood Then
                Throw New InvalidOperationException("PUBLISH (subid) failed: " &
                    subIdPublish.Quality.ToString() & " - " & subIdPublish.Message)
            End If

            Dim subIdReceived As PlccomMqttMessage = subIdClient.Receive(3000)
            If subIdReceived Is Nothing Then
                Throw New InvalidOperationException("No message received for the Subscription Identifier demo.")
            End If
            Console.WriteLine("    delivered subscription identifiers: [" &
                String.Join(", ", subIdReceived.SubscriptionIdentifiers) & "] (expected [77])")
        Finally
            subIdClient.Dispose()
        End Try

        Console.WriteLine()

        ' =====================================================================
        ' Part B: No Local (two clients - one publishes its own topic, one other)
        ' =====================================================================
        Console.WriteLine("  === Part B: No Local ===")
        Const noLocalTopic As String = "plccom/workshop/22/nolocal"

        Dim self As PlccomMqttClient = New PlccomMqttClientBuilder().WithLicense(LicenseUser, LicenseSerial).
            WithIdentifier("plccom-workshop-22-self").
            WithEndpoint(ResolveBrokerEndpoint()).
            UseMqtt5().
            WithKeepAliveSeconds(30).
            Build()
        Dim other As PlccomMqttClient = New PlccomMqttClientBuilder().WithLicense(LicenseUser, LicenseSerial).
            WithIdentifier("plccom-workshop-22-other").
            WithEndpoint(ResolveBrokerEndpoint()).
            UseMqtt5().
            WithKeepAliveSeconds(30).
            Build()
        Try
            Dim selfConnect As PlccomMqttConnectResult = self.Connect()
            If Not selfConnect.IsGood Then
                Throw New InvalidOperationException("CONNECT (self) failed: " &
                    selfConnect.Quality.ToString() & " - " & selfConnect.Message)
            End If
            Dim otherConnect As PlccomMqttConnectResult = other.Connect()
            If Not otherConnect.IsGood Then
                Throw New InvalidOperationException("CONNECT (other) failed: " &
                    otherConnect.Quality.ToString() & " - " & otherConnect.Message)
            End If

            ' With No Local, the broker will not send this client its OWN messages
            ' on this subscription - a simple way to avoid echo/feedback loops.
            Dim noLocalSubscribe As PlccomMqttSubscribeResult = self.CreateSubscribeBuilder(noLocalTopic).WithQos1().WithNoLocal().Send()
            If Not noLocalSubscribe.IsGood Then
                Throw New InvalidOperationException("SUBSCRIBE (no local) failed: " &
                    noLocalSubscribe.Quality.ToString() & " - " & noLocalSubscribe.Message)
            End If

            ' The client publishes to the same topic it subscribed to. Because of
            ' No Local, it must NOT receive this message back.
            Dim selfPublish As PlccomMqttPublishResult = self.CreatePublishBuilder(noLocalTopic, "my own message").WithQos1().Send()
            If Not selfPublish.IsGood Then
                Throw New InvalidOperationException("PUBLISH (self) failed: " &
                    selfPublish.Quality.ToString() & " - " & selfPublish.Message)
            End If
            Dim ownEcho As PlccomMqttMessage = self.Receive(600)
            If ownEcho IsNot Nothing Then
                Throw New InvalidOperationException("No Local should have suppressed the client's own message.")
            End If
            Console.WriteLine("    own message: suppressed by No Local (as expected)")

            ' A different client publishes the same topic. No Local only filters
            ' the SAME client, so this message must still arrive.
            Dim otherPublish As PlccomMqttPublishResult = other.CreatePublishBuilder(noLocalTopic, "message from another client").WithQos1().Send()
            If Not otherPublish.IsGood Then
                Throw New InvalidOperationException("PUBLISH (other) failed: " &
                    otherPublish.Quality.ToString() & " - " & otherPublish.Message)
            End If
            Dim external As PlccomMqttMessage = self.Receive(3000)
            If external Is Nothing Then
                Throw New InvalidOperationException("No Local must not suppress another client's message.")
            End If
            Console.WriteLine("    other client's message: received '" & external.GetPayloadText() & "'")
        Finally
            other.Dispose()
            self.Dispose()
        End Try

        Console.WriteLine()

        ' =====================================================================
        ' Part C: Retain As Published (a normal and a retain-as-published sub)
        ' =====================================================================
        Console.WriteLine("  === Part C: Retain As Published ===")
        Const rapTopic As String = "plccom/workshop/22/retain-as-published"

        Dim normalSub As PlccomMqttClient = New PlccomMqttClientBuilder().WithLicense(LicenseUser, LicenseSerial).
            WithIdentifier("plccom-workshop-22-normal").
            WithEndpoint(ResolveBrokerEndpoint()).
            UseMqtt5().
            WithKeepAliveSeconds(30).
            Build()
        Dim rapSub As PlccomMqttClient = New PlccomMqttClientBuilder().WithLicense(LicenseUser, LicenseSerial).
            WithIdentifier("plccom-workshop-22-rap").
            WithEndpoint(ResolveBrokerEndpoint()).
            UseMqtt5().
            WithKeepAliveSeconds(30).
            Build()
        Dim publisher As PlccomMqttClient = New PlccomMqttClientBuilder().WithLicense(LicenseUser, LicenseSerial).
            WithIdentifier("plccom-workshop-22-publisher").
            WithEndpoint(ResolveBrokerEndpoint()).
            UseMqtt5().
            WithKeepAliveSeconds(30).
            Build()
        Try
            Dim normalConnect As PlccomMqttConnectResult = normalSub.Connect()
            If Not normalConnect.IsGood Then
                Throw New InvalidOperationException("CONNECT (normal subscriber) failed: " &
                    normalConnect.Quality.ToString() & " - " & normalConnect.Message)
            End If
            Dim rapConnect As PlccomMqttConnectResult = rapSub.Connect()
            If Not rapConnect.IsGood Then
                Throw New InvalidOperationException("CONNECT (retain-as-published subscriber) failed: " &
                    rapConnect.Quality.ToString() & " - " & rapConnect.Message)
            End If
            Dim publisherConnect As PlccomMqttConnectResult = publisher.Connect()
            If Not publisherConnect.IsGood Then
                Throw New InvalidOperationException("CONNECT (publisher) failed: " &
                    publisherConnect.Quality.ToString() & " - " & publisherConnect.Message)
            End If

            ' Normally, when a live (already subscribed) client receives a message,
            ' the broker clears the retain flag. Retain As Published keeps it set,
            ' so this subscriber can still tell the message was published retained.
            ' (Retain Handling, by contrast, would control whether OLD retained
            '  messages are replayed at subscribe time - not shown separately here.)
            Dim normalSubscribe As PlccomMqttSubscribeResult = normalSub.CreateSubscribeBuilder(rapTopic).WithQos1().Send()
            If Not normalSubscribe.IsGood Then
                Throw New InvalidOperationException("SUBSCRIBE (normal) failed: " &
                    normalSubscribe.Quality.ToString() & " - " & normalSubscribe.Message)
            End If
            Dim rapSubscribe As PlccomMqttSubscribeResult = rapSub.CreateSubscribeBuilder(rapTopic).WithQos1().WithRetainAsPublished().Send()
            If Not rapSubscribe.IsGood Then
                Throw New InvalidOperationException("SUBSCRIBE (retain as published) failed: " &
                    rapSubscribe.Quality.ToString() & " - " & rapSubscribe.Message)
            End If

            Dim retainedLive As PlccomMqttPublishResult = publisher.CreatePublishBuilder(rapTopic, "live retained value").
                WithQos1().
                WithRetain().
                Send()
            If Not retainedLive.IsGood Then
                Throw New InvalidOperationException("PUBLISH (retained live) failed: " &
                    retainedLive.Quality.ToString() & " - " & retainedLive.Message)
            End If

            Dim normal As PlccomMqttMessage = normalSub.Receive(3000)
            Dim rap As PlccomMqttMessage = rapSub.Receive(3000)
            If normal Is Nothing OrElse rap Is Nothing Then
                Throw New InvalidOperationException("Both subscribers should receive the live retained publish.")
            End If
            Console.WriteLine("    normal subscriber retain flag           : " & normal.Retain.ToString() &
                " (expected False)")
            Console.WriteLine("    retain-as-published subscriber retain fl: " & rap.Retain.ToString() &
                " (expected True)")

            Console.WriteLine()
            Console.WriteLine("  Success: subscription options changed delivery exactly as MQTT 5 defines.")
        Finally
            publisher.Dispose()
            rapSub.Dispose()
            normalSub.Dispose()
        End Try
    End Sub

    ' Small private helper, kept inside this same workshop module on purpose: it
    ' only resolves the broker endpoint (constant, or an optional environment
    ' variable override for automation). It carries no MQTT learning logic.
    Private Function ResolveBrokerEndpoint() As String
        Return If(Environment.GetEnvironmentVariable("PLCCOM_MQTT_WORKSHOP_ENDPOINT"), BrokerEndpoint)
    End Function

End Module

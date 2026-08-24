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
''' Workshop 33 - Shared Subscriptions (Resilience)
'''
''' <para>WHAT THIS WORKSHOP SHOWS<br/>
''' How to load-balance consumers with MQTT 5 Shared Subscriptions. Several
''' clients join the same group using a $share/&lt;group&gt;/&lt;filter&gt; Topic
''' Filter, and the broker delivers each matching message to only ONE member of
''' the group. A normal (non-shared) subscription would instead deliver every
''' message to every subscriber.</para>
'''
''' <para>WHEN YOU NEED THIS IN REAL APPLICATIONS<br/>
''' Scaling out worker-style processing: several equal workers share the load of
''' a job or telemetry topic, and you can add or remove workers without changing
''' the publishers. It is the MQTT-standard alternative to an extra message-queue
''' product for simple fan-out-to-one distribution.</para>
'''
''' <para>BROKER FOR THIS WORKSHOP<br/>
''' This client workshop needs a running MQTT 5 broker that supports Shared
''' Subscriptions. Start Broker Workshop 11 (First Broker) first, or point
''' BrokerEndpoint below at any such broker (for example a local Mosquitto). No
''' broker is embedded here, so a client-only PLCcom license is enough. Override
''' with PLCCOM_MQTT_WORKSHOP_ENDPOINT=mqtt://host:port .</para>
'''
''' <para>MQTT TERMS USED HERE<br/>
''' - Shared Subscription : the wire Topic Filter $share/&lt;group&gt;/&lt;filter&gt;.
'''                         The part after the group name is the normal filter.<br/>
''' - Consumer group      : all clients that subscribe with the same share name;
'''                         the broker distributes messages among them.</para>
'''
''' <para>HOW THIS WORKSHOP IS WRITTEN<br/>
''' Both workers and the publisher are built and connected inline in Start(), and
''' every CONNECT / SUBSCRIBE / PUBLISH result is checked in place. Nothing is
''' hidden in a helper method.</para>
'''
''' <para>EXPECTED RESULT<br/>
''' A batch of jobs published to the shared topic is distributed across two
''' workers, and the total number of jobs received equals the number published.</para>
''' </summary>
Public Module _33_SharedSubscriptions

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

    Private Const JobTopic As String = "plccom/workshop/33/jobs"
    Private Const ShareName As String = "plccom-workers"
    Private Const JobCount As Integer = 6

    ''' <summary>Opens the console and runs the workshop.</summary>
    Public Sub Main()
        Console.OutputEncoding = System.Text.Encoding.UTF8
        Console.WriteLine("PLCcom MQTT Workshop 33 - Shared Subscriptions")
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

    ''' <summary>Distributes a batch of jobs across two shared-subscription workers.</summary>
    Public Sub Start()
        Console.WriteLine("╔════════════════════════════════════════════════════════════════════════════╗")
        Console.WriteLine("║  What this workshop demonstrates                                           ║")
        Console.WriteLine("║                                                                            ║")
        Console.WriteLine("║  Shared Subscriptions - the MQTT 5 way to load-balance consumers.          ║")
        Console.WriteLine("║                                                                            ║")
        Console.WriteLine("║  Several clients join one group with $share/<group>/<filter>. The broker   ║")
        Console.WriteLine("║  delivers each matching message to only ONE member of the group, instead   ║")
        Console.WriteLine("║  of broadcasting it to all members (as a normal subscription would).       ║")
        Console.WriteLine("║                                                                            ║")
        Console.WriteLine("║  This scales out worker-style processing without an extra queue product.   ║")
        Console.WriteLine("║                                                                            ║")
        Console.WriteLine("║  Expected result: a batch of jobs is distributed across two workers; the   ║")
        Console.WriteLine("║  total received equals the total published.                                ║")
        Console.WriteLine("╚════════════════════════════════════════════════════════════════════════════╝")
        Console.WriteLine()

        Console.WriteLine("  Broker endpoint : " & ResolveBrokerEndpoint())
        Console.WriteLine()

        ' Two workers and one publisher, each built and connected inline. All three
        ' are ordinary MQTT 5 clients; the CONNECT result is checked for each.
        Dim workerA As PlccomMqttClient = New PlccomMqttClientBuilder().WithLicense(LicenseUser, LicenseSerial).
            WithIdentifier("plccom-workshop-33-worker-a").
            WithEndpoint(ResolveBrokerEndpoint()).
            UseMqtt5().
            WithKeepAliveSeconds(30).
            Build()
        Dim workerB As PlccomMqttClient = New PlccomMqttClientBuilder().WithLicense(LicenseUser, LicenseSerial).
            WithIdentifier("plccom-workshop-33-worker-b").
            WithEndpoint(ResolveBrokerEndpoint()).
            UseMqtt5().
            WithKeepAliveSeconds(30).
            Build()
        Dim publisher As PlccomMqttClient = New PlccomMqttClientBuilder().WithLicense(LicenseUser, LicenseSerial).
            WithIdentifier("plccom-workshop-33-publisher").
            WithEndpoint(ResolveBrokerEndpoint()).
            UseMqtt5().
            WithKeepAliveSeconds(30).
            Build()
        Try
            Dim connectA As PlccomMqttConnectResult = workerA.Connect()
            If Not connectA.IsGood Then
                Throw New InvalidOperationException("CONNECT (worker A) failed: " &
                    connectA.Quality.ToString() & " - " & connectA.Message)
            End If
            Dim connectB As PlccomMqttConnectResult = workerB.Connect()
            If Not connectB.IsGood Then
                Throw New InvalidOperationException("CONNECT (worker B) failed: " &
                    connectB.Quality.ToString() & " - " & connectB.Message)
            End If
            Dim connectPublisher As PlccomMqttConnectResult = publisher.Connect()
            If Not connectPublisher.IsGood Then
                Throw New InvalidOperationException("CONNECT (publisher) failed: " &
                    connectPublisher.Quality.ToString() & " - " & connectPublisher.Message)
            End If

            ' -- Step 1: both workers join the SAME shared group --------------
            ' WithSharedSubscription(ShareName) turns the plain filter into
            ' "$share/plccom-workers/plccom/workshop/33/jobs". Both workers use
            ' the same share name, so they form one consumer group.
            Console.WriteLine("  Two workers join shared group '" & ShareName & "' on " & JobTopic)
            Dim subscribeA As PlccomMqttSubscribeResult = workerA.CreateSubscribeBuilder(JobTopic).
                WithSharedSubscription(ShareName).
                WithQos1().
                Send()
            If Not subscribeA.IsGood Then
                Throw New InvalidOperationException("SUBSCRIBE (worker A) failed: " &
                    subscribeA.Quality.ToString() & " - " & subscribeA.Message)
            End If
            Dim subscribeB As PlccomMqttSubscribeResult = workerB.CreateSubscribeBuilder(JobTopic).
                WithSharedSubscription(ShareName).
                WithQos1().
                Send()
            If Not subscribeB.IsGood Then
                Throw New InvalidOperationException("SUBSCRIBE (worker B) failed: " &
                    subscribeB.Quality.ToString() & " - " & subscribeB.Message)
            End If

            ' -- Step 2: publish a batch of jobs ------------------------------
            ' The publisher uses the PLAIN topic (never the $share prefix). The
            ' broker spreads these jobs across the group members. Each publish
            ' result is checked so a failure is visible immediately.
            Console.WriteLine("  Publishing " & JobCount.ToString() & " jobs ...")
            For i As Integer = 1 To JobCount
                Dim jobPublish As PlccomMqttPublishResult = publisher.CreatePublishBuilder(JobTopic, "job-" & i.ToString()).
                    WithQos1().
                    WithPayloadFormatUtf8().
                    Send()
                If Not jobPublish.IsGood Then
                    Throw New InvalidOperationException("PUBLISH (job-" & i.ToString() & ") failed: " &
                        jobPublish.Quality.ToString() & " - " & jobPublish.Message)
                End If
            Next

            ' -- Step 3: drain both workers and count the distribution --------
            ' We alternate short receives on both workers until no more jobs
            ' arrive. The exact split between workers is broker-defined, so we
            ' only assert that the TOTAL matches what was published.
            Dim countA As Integer = 0
            Dim countB As Integer = 0
            Dim progress As Boolean = True
            While progress
                progress = False
                Dim a As PlccomMqttMessage = workerA.Receive(700)
                If a IsNot Nothing Then
                    countA += 1
                    progress = True
                    Console.WriteLine("    worker A processed: " & a.GetPayloadText())
                End If
                Dim b As PlccomMqttMessage = workerB.Receive(700)
                If b IsNot Nothing Then
                    countB += 1
                    progress = True
                    Console.WriteLine("    worker B processed: " & b.GetPayloadText())
                End If
            End While

            Console.WriteLine()
            Console.WriteLine("  Distribution: worker A = " & countA.ToString() & ", worker B = " & countB.ToString() &
                ", total = " & (countA + countB).ToString() & " of " & JobCount.ToString())
            If countA + countB <> JobCount Then
                Throw New InvalidOperationException("The shared group did not deliver every job exactly once.")
            End If
            Console.WriteLine()
            Console.WriteLine("  Success: the shared subscription load-balanced all jobs across the workers.")
        Finally
            publisher.Dispose()
            workerB.Dispose()
            workerA.Dispose()
        End Try
    End Sub

    ' Small private helper, kept inside this same workshop module on purpose: it
    ' only resolves the broker endpoint (constant, or an optional environment
    ' variable override for automation). It carries no MQTT learning logic.
    Private Function ResolveBrokerEndpoint() As String
        Return If(Environment.GetEnvironmentVariable("PLCCOM_MQTT_WORKSHOP_ENDPOINT"), BrokerEndpoint)
    End Function

End Module

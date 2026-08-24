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
Imports System.Threading.Tasks
Imports PLCcom.Mqtt.Client

''' <summary>
''' Workshop 32 - Asynchronous Client API (Resilience)
'''
''' <para>WHAT THIS WORKSHOP SHOWS<br/>
''' The asynchronous face of the client. Every operation (connect, subscribe,
''' publish, receive) returns a Task that is awaited instead of blocking the
''' calling thread, so MQTT work can be composed with a UI event loop, a service
''' scheduler or other background tasks. The MQTT protocol is exactly the same
''' as in the blocking workshops; only the .NET programming style changes.</para>
'''
''' <para>WHEN YOU NEED THIS IN REAL APPLICATIONS<br/>
''' Desktop or web UIs that must stay responsive, gateways that multiplex many
''' connections, and services that want to chain MQTT steps with other
''' asynchronous work without dedicating a blocking thread to each operation.</para>
'''
''' <para>BROKER FOR THIS WORKSHOP<br/>
''' This client workshop needs a running MQTT broker. Start Broker Workshop 11
''' (First Broker) first, or point BrokerEndpoint below at any MQTT broker of
''' your choice (for example a local Mosquitto). No broker is embedded here, so
''' a client-only PLCcom license is enough. Override with
''' PLCCOM_MQTT_WORKSHOP_ENDPOINT=mqtt://host:port .</para>
'''
''' <para>MQTT TERMS USED HERE<br/>
''' - Asynchronous API : the same publish/subscribe operations, returning Tasks
'''                      the caller awaits or composes instead of blocking.<br/>
''' - AsAsyncClient()  : returns a non-blocking facade over the same client;
'''                      both faces share one MQTT connection.</para>
'''
''' <para>EXPECTED RESULT<br/>
''' Connect, subscribe, publish and receive all complete through awaited Tasks,
''' and the published message is received asynchronously.</para>
''' </summary>
Public Module _32_AsyncApi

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
    ' Start Broker Workshop 11, or change this to any MQTT broker you like.
    ' The scheme must be mqtt:// / mqtts:// / ws:// / wss:// - not tcp:// .
    Private Const BrokerEndpoint As String = "mqtt://localhost:1883"
    ' =========================================================================

    Private Const Topic As String = "plccom/workshop/32/async"

    ''' <summary>Opens the console and runs the workshop.</summary>
    ''' <remarks>
    ''' Visual Basic has no asynchronous entry point, so Main stays synchronous and
    ''' blocks on the asynchronous <see cref="Start"/> through GetAwaiter().GetResult().
    ''' That rethrows any failure unwrapped, so the Catch below behaves exactly like
    ''' awaiting the Task would.
    ''' </remarks>
    Public Sub Main()
        Console.OutputEncoding = System.Text.Encoding.UTF8
        Console.WriteLine("PLCcom MQTT Workshop 32 - Asynchronous Client API")
        Console.WriteLine()
        Try
            Start().GetAwaiter().GetResult()
        Catch ex As Exception
            Console.WriteLine()
            Console.WriteLine("  This workshop needs a running MQTT broker at " & ResolveBrokerEndpoint() & ".")
            Console.WriteLine("  Start Broker Workshop 11 (or a local Mosquitto) and run again.")
            Console.WriteLine("  Technical detail: " & ex.Message)
        Finally
            Console.WriteLine()
            Console.Write("  Press ENTER to exit...")
            Console.ReadLine()
        End Try
    End Sub

    ''' <summary>Runs one publish/subscribe flow using the asynchronous API.</summary>
    Public Async Function Start() As Task
        Console.WriteLine("╔════════════════════════════════════════════════════════════════════════════╗")
        Console.WriteLine("║  What this workshop demonstrates                                           ║")
        Console.WriteLine("║                                                                            ║")
        Console.WriteLine("║  The asynchronous client API: the same MQTT operations, but returning      ║")
        Console.WriteLine("║  Tasks that are awaited instead of blocking the calling thread.            ║")
        Console.WriteLine("║                                                                            ║")
        Console.WriteLine("║  Use it in UIs, services and gateways that must keep doing other work      ║")
        Console.WriteLine("║  while connect, subscribe, publish and receive are in progress.            ║")
        Console.WriteLine("║                                                                            ║")
        Console.WriteLine("║  The MQTT protocol is identical - only the .NET programming style differs. ║")
        Console.WriteLine("║                                                                            ║")
        Console.WriteLine("║  Expected result: connect, subscribe, publish and receive all complete     ║")
        Console.WriteLine("║  through awaited Tasks, and the published message is received.             ║")
        Console.WriteLine("╚════════════════════════════════════════════════════════════════════════════╝")
        Console.WriteLine()

        Console.WriteLine("  Broker endpoint : " & ResolveBrokerEndpoint())
        Console.WriteLine()

        Dim client As PlccomMqttClient = New PlccomMqttClientBuilder().WithLicense(LicenseUser, LicenseSerial).
            WithIdentifier("plccom-workshop-32").
            WithEndpoint(ResolveBrokerEndpoint()).
            UseMqtt5().
            WithKeepAliveSeconds(30).
            Build()

        ' AsAsyncClient() returns a non-blocking facade over the same client.
        Dim asyncClient As PlccomMqttAsyncClient = client.AsAsyncClient()
        Try
            ' -- Step 1: connect asynchronously -------------------------------
            ' Each call returns a Task. We await here to keep the workshop
            ' linear, but an application could compose the Tasks with WhenAll,
            ' ContinueWith or other asynchronous work instead of awaiting inline.
            Console.WriteLine("  await ConnectAsync() ...")
            Dim connectResult As PlccomMqttConnectResult = Await asyncClient.ConnectAsync()
            If Not connectResult.IsGood Then
                Throw New InvalidOperationException("CONNECT failed: " &
                    connectResult.Quality.ToString() & " - " & connectResult.Message)
            End If
            Console.WriteLine("    connected")

            ' -- Step 2: subscribe and publish asynchronously -----------------
            Console.WriteLine("  await SendAsync() on the subscribe and publish builders ...")
            Dim subscribeResult As PlccomMqttSubscribeResult = Await asyncClient.CreateSubscribeBuilder(Topic).
                WithQos1().
                SendAsync()
            If Not subscribeResult.IsGood Then
                Throw New InvalidOperationException("SUBSCRIBE failed: " &
                    subscribeResult.Quality.ToString() & " - " & subscribeResult.Message)
            End If
            Dim publishResult As PlccomMqttPublishResult = Await asyncClient.CreatePublishBuilder(Topic, "task-based message").
                WithQos1().
                WithPayloadFormatUtf8().
                SendAsync()
            If Not publishResult.IsGood Then
                Throw New InvalidOperationException("PUBLISH failed: " &
                    publishResult.Quality.ToString() & " - " & publishResult.Message)
            End If
            Console.WriteLine("    subscribed and published")

            ' -- Step 3: receive asynchronously -------------------------------
            Console.WriteLine("  await ReceiveAsync() ...")
            Dim message As PlccomMqttMessage = Await asyncClient.ReceiveAsync(3000)
            If message Is Nothing Then
                Throw New InvalidOperationException("The async message was not received in time.")
            End If
            Console.WriteLine("    received: '" & message.GetPayloadText() & "'")

            Console.WriteLine()
            Console.WriteLine("  Success: the full MQTT flow completed through awaited Tasks.")
        Finally
            ' Disposing the underlying client releases the shared connection of
            ' both the blocking and the asynchronous face.
            client.Dispose()
        End Try
    End Function

    ' Small private helper, kept inside this same workshop module on purpose: it
    ' only resolves the broker endpoint (constant, or an optional environment
    ' variable override for automation). It carries no MQTT learning logic.
    Private Function ResolveBrokerEndpoint() As String
        Return If(Environment.GetEnvironmentVariable("PLCCOM_MQTT_WORKSHOP_ENDPOINT"), BrokerEndpoint)
    End Function

End Module

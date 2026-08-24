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
Imports System.Globalization
Imports System.Threading
Imports PLCcom.Mqtt.Broker

''' <summary>
''' Workshop 21 - Embedded Broker in a .NET Application (Embedded)
'''
''' <para>WHAT THIS WORKSHOP SHOWS<br/>
''' How a .NET application can host the broker itself and exchange data with it
''' directly, without opening a network MQTT client back into its own process.
''' It covers the whole embedded surface in one scenario: owning the broker
''' lifecycle, publishing in-process values (text, numbers, JSON, with publish
''' metadata and in a batch) and reacting to messages with an in-process listener
''' (a command handler). External network MQTT clients keep working the whole
''' time - the in-process API is just an additional, trusted local path.</para>
'''
''' <para>WHEN YOU NEED THIS IN REAL APPLICATIONS<br/>
''' Self-contained products and edge gateways that already hold values in memory
''' and want to expose them over MQTT, and that must react to incoming commands
''' in the same process - all without the overhead of a loopback client.</para>
'''
''' <para>MATCHING CLIENT<br/>
''' External participants can use Client Workshop 11 (basic) or 24 (JSON). This
''' workshop stays broker-only and does not reference the client API.</para>
'''
''' <para>MQTT TERMS USED HERE<br/>
''' - Embedded broker      : the broker runs inside the application process; the
'''                          application owns Start() and Stop().<br/>
''' - In-process publish   : broker.Publish(...) turns an application value into a
'''                          normal MQTT publication (no network client involved).<br/>
''' - Publish metadata     : QoS, retain, and MQTT 5 metadata (Content Type,
'''                          Payload Format, User Properties) via
'''                          MqttBrokerPublishMetadata.<br/>
''' - In-process listener  : broker.Listen(filter, handler) delivers matching
'''                          messages to .NET code directly (here a command handler).</para>
'''
''' <para>EXPECTED RESULT<br/>
''' The in-process command handler receives a command published in-process, and
''' several application values (telemetry, a batch, and JSON) are published into
''' the broker.</para>
''' </summary>
Public Module _21_EmbeddedBrokerInDotnetApp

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
        Console.WriteLine("PLCcom MQTT Broker Workshop 21 - Embedded Broker in a .NET Application")
        Console.WriteLine()
        Try
            Start()
        Catch ex As Exception
            Console.WriteLine()
            Console.WriteLine("  The embedded broker scenario failed.")
            Console.WriteLine("  Technical detail: " & ex.Message)
        Finally
            Console.WriteLine()
            Console.Write("  Press ENTER to exit...")
            Console.ReadLine()
        End Try
    End Sub

    ''' <summary>Runs the embedded publish/listen scenario inside one process.</summary>
    Public Sub Start()
        Console.WriteLine("╔════════════════════════════════════════════════════════════════════════════╗")
        Console.WriteLine("║  What this workshop demonstrates                                           ║")
        Console.WriteLine("║                                                                            ║")
        Console.WriteLine("║  An MQTT broker embedded in your own .NET application: your code owns the  ║")
        Console.WriteLine("║  broker lifecycle and exchanges data WITHOUT any network client.           ║")
        Console.WriteLine("║                                                                            ║")
        Console.WriteLine("║  In-process publish: turn values already in memory into MQTT publications  ║")
        Console.WriteLine("║  (text, numbers, JSON; with QoS / retain / MQTT 5 metadata; in batches).   ║")
        Console.WriteLine("║  In-process listen: react to matching topics directly in .NET (e.g. a      ║")
        Console.WriteLine("║  command handler), while external MQTT clients still work normally.        ║")
        Console.WriteLine("║                                                                            ║")
        Console.WriteLine("║  Pair with Client Workshops 11 and 24 for the external side.               ║")
        Console.WriteLine("║                                                                            ║")
        Console.WriteLine("║  Expected result: an in-process command is received by the .NET listener,  ║")
        Console.WriteLine("║  and application values are published into the broker.                     ║")
        Console.WriteLine("╚════════════════════════════════════════════════════════════════════════════╝")
        Console.WriteLine()

        ' -- Step 1: the application owns the broker --------------------------
        Console.WriteLine("  Starting the embedded broker (owned by this application) ...")
        Dim broker As PlccomMqttBroker = New PlccomMqttBrokerBuilder().WithLicense(LicenseUser, LicenseSerial).
            WithTcpListener("127.0.0.1", 1883). ' standard MQTT port
            Start()

        Dim commandListener As MqttBrokerListenerHandle = Nothing
        Try
            Console.WriteLine("  Broker running on mqtt://127.0.0.1:" & broker.BoundListeners(0).Port.ToString())

            ' -- Step 2: react to commands with an in-process listener --------
            ' broker.Listen(...) delivers matching messages to .NET code directly.
            ' A '+' matches exactly one topic level, so this handles a command on
            ' any line. Keep the callback fast; offload slow work to a Task.
            Using commandReceived As New ManualResetEventSlim(False)
                commandListener = broker.Listen("plant/+/command",
                    PlccomMqttBrokerQualityOfService.AtLeastOnce,
                    Sub(message)
                        Console.WriteLine("    [command handler] topic=" & message.TopicName &
                            " payload=" & message.GetPayloadText())
                        commandReceived.Set()
                    End Sub)
                Console.WriteLine("  In-process command handler is listening on plant/+/command.")

                ' -- Step 3: publish application telemetry with publish metadata ---
                ' These values already exist in the process; broker.Publish(...) turns
                ' them into MQTT publications. Here we add QoS, retain and MQTT 5
                ' metadata so subscribers get context and the latest value is kept.
                Console.WriteLine()
                Console.WriteLine("  Publishing telemetry with QoS 1, retain and MQTT 5 metadata ...")
                broker.Publish("plant/line1/temperature",
                    (42.8).ToString(CultureInfo.InvariantCulture),
                    PlccomMqttBrokerQualityOfService.AtLeastOnce,
                    True,
                    MqttBrokerPublishMetadata.CreateBuilder().
                        WithPayloadFormatUtf8().
                        WithContentType("text/plain").
                        AddUserProperty("unit", "celsius").
                        Build())

                ' -- Step 4: publish a batch of readings --------------------------
                ' A "batch" is simply several publications; each stays an independent
                ' MQTT message, so normal per-topic delivery and retain rules apply.
                Console.WriteLine("  Publishing a batch of readings ...")
                Dim readings As Double() = {41.9, 42.1, 42.4, 42.8}
                For i As Integer = 0 To readings.Length - 1
                    broker.Publish("plant/line1/history/" & i.ToString(),
                        readings(i).ToString(CultureInfo.InvariantCulture),
                        PlccomMqttBrokerQualityOfService.AtLeastOnce)
                Next
                Console.WriteLine("    published " & readings.Length.ToString() & " readings, each as its own message.")

                ' -- Step 5: publish a JSON payload -------------------------------
                ' PublishJson(...) serializes the object with System.Text.Json and
                ' marks the message as application/json, so any receiver (or a generic
                ' MQTT tool) recognizes the format without guessing.
                Console.WriteLine("  Publishing a JSON status payload ...")
                broker.PublishJson("plant/line1/status",
                    New With {.machine = "line1", .running = True, .rpm = 1480},
                    PlccomMqttBrokerQualityOfService.AtLeastOnce,
                    True)

                ' -- Step 6: drive the command flow in-process --------------------
                ' To show the command handler working without an external client, the
                ' application publishes a command in-process. In production this would
                ' usually arrive from a network client; the handler code is the same.
                Console.WriteLine()
                Console.WriteLine("  Publishing an in-process command to trigger the handler ...")
                broker.Publish("plant/line1/command", "start", PlccomMqttBrokerQualityOfService.AtLeastOnce)

                If Not commandReceived.Wait(TimeSpan.FromSeconds(3)) Then
                    Throw New InvalidOperationException("The in-process command handler did not receive the command.")
                End If

                Console.WriteLine()
                Console.WriteLine("  Success: the application published values and handled a command in-process.")
            End Using
        Finally
            ' -- Step 7: clean shutdown ---------------------------------------
            commandListener?.Close()
            broker.Stop()
            Console.WriteLine("  Broker stopped.")
        End Try
    End Sub

End Module

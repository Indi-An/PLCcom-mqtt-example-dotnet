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
Imports System.Threading
Imports PLCcom.Mqtt.Broker
Imports PLCcom.Mqtt.Diagnostics

''' <summary>
''' Workshop 42 - Admin and Diagnostics (Service)
'''
''' <para>WHAT THIS WORKSHOP SHOWS<br/>
''' Operating the broker: read-only admin snapshots, safe counter reset and
''' structured diagnostics. Admin.Snapshot() reports running state, ports,
''' retained messages, sessions and counters without changing anything;
''' ResetCounters() starts a fresh measurement window but keeps retained messages
''' and sessions intact. A diagnostic listener receives structured events, and a
''' failing in-process listener is contained and reported instead of stopping the
''' broker.</para>
'''
''' <para>WHEN YOU NEED THIS IN REAL APPLICATIONS<br/>
''' Monitoring dashboards, health checks and support: observe what the broker is
''' doing without disturbing it, and forward structured diagnostics into your own
''' logging or monitoring pipeline.</para>
'''
''' <para>MATCHING CLIENT<br/>
''' None required; this workshop drives everything in-process.</para>
'''
''' <para>MQTT TERMS USED HERE<br/>
''' - Admin snapshot : a read-only view of broker state (statistics, ports,
'''                    retained messages, sessions, counters).<br/>
''' - Counter reset  : ResetCounters() clears the counters only - state such as
'''                    retained messages and sessions is preserved.<br/>
''' - Diagnostics    : structured events (severity, category, code, message)
'''                    delivered to your listener.</para>
'''
''' <para>EXPECTED RESULT<br/>
''' Snapshot and counters are shown, and a provoked listener failure is reported
''' as a diagnostic while the broker stays alive.</para>
''' </summary>
Public Module _42_AdminAndDiagnostics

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

    Private Const StateTopic As String = "plant/line1/state"
    Private Const ProbeTopic As String = "plant/line1/probe"

    ''' <summary>Opens the console and runs the workshop.</summary>
    Public Sub Main()
        Console.OutputEncoding = System.Text.Encoding.UTF8
        Console.WriteLine("PLCcom MQTT Broker Workshop 42 - Admin and Diagnostics")
        Console.WriteLine()
        Try
            Start()
        Catch ex As Exception
            Console.WriteLine()
            Console.WriteLine("  The admin/diagnostics scenario failed.")
            Console.WriteLine("  Technical detail: " & ex.Message)
        Finally
            Console.WriteLine()
            Console.Write("  Press ENTER to exit...")
            Console.ReadLine()
        End Try
    End Sub

    ''' <summary>Reads a snapshot, resets counters and reports a provoked listener failure.</summary>
    Public Sub Start()
        Console.WriteLine("╔════════════════════════════════════════════════════════════════════════════╗")
        Console.WriteLine("║  What this workshop demonstrates                                           ║")
        Console.WriteLine("║                                                                            ║")
        Console.WriteLine("║  Operating the broker: read-only admin snapshots, safe counter reset and   ║")
        Console.WriteLine("║  structured diagnostics.                                                   ║")
        Console.WriteLine("║                                                                            ║")
        Console.WriteLine("║  Admin.Snapshot() reports running state, ports, retained messages,         ║")
        Console.WriteLine("║  sessions and counters without changing anything. ResetCounters() starts a ║")
        Console.WriteLine("║  fresh measurement window but keeps retained messages and sessions intact. ║")
        Console.WriteLine("║                                                                            ║")
        Console.WriteLine("║  A diagnostic listener receives structured events; a failing in-process    ║")
        Console.WriteLine("║  listener is contained and reported instead of stopping the broker.        ║")
        Console.WriteLine("║                                                                            ║")
        Console.WriteLine("║  Expected result: snapshot and counters are shown, and a provoked listener ║")
        Console.WriteLine("║  failure is reported as a diagnostic while the broker stays alive.         ║")
        Console.WriteLine("╚════════════════════════════════════════════════════════════════════════════╝")
        Console.WriteLine()

        ' -- Step 1: start the broker with a diagnostic listener --------------
        ' The listener you implement is the small class at the bottom; it prints
        ' every event and signals when the expected listener-failure code arrives.
        Using listenerFailureReported As New ManualResetEventSlim(False)
            Dim diagnostics As New WorkshopDiagnosticListener(listenerFailureReported)
            Dim broker As PlccomMqttBroker = New PlccomMqttBrokerBuilder().WithLicense(LicenseUser, LicenseSerial).
                WithTcpPort(1883). ' standard MQTT port
                WithDiagnosticLevel(PlccomMqttDiagnosticLevel.Warning).
                WithDiagnosticListener(diagnostics).
                Start()

            Dim failingListener As MqttBrokerListenerHandle = Nothing
            Try
                ' -- Step 2: create some state and read a snapshot ----------------
                broker.Publish(StateTopic, "operational",
                    PlccomMqttBrokerQualityOfService.AtLeastOnce,
                    True)

                Dim snapshot As MqttBrokerAdminSnapshot = broker.Admin.Snapshot()
                Console.WriteLine("  Admin snapshot:")
                Console.WriteLine("    running              : " & snapshot.Statistics.Running.ToString())
                Console.WriteLine("    bound ports          : [" & String.Join(", ", snapshot.BoundPorts) & "]")
                Console.WriteLine("    retained messages    : " & snapshot.RetainedMessages.Count.ToString())
                Console.WriteLine("    application publishes: " & snapshot.Counters.ApplicationPublishes.ToString())

                ' -- Step 3: reset counters (state is preserved) ------------------
                Console.WriteLine()
                Console.WriteLine("  Resetting counters (retained messages and sessions are kept) ...")
                broker.Admin.ResetCounters()
                Dim afterReset As MqttBrokerAdminSnapshot = broker.Admin.Snapshot()
                Console.WriteLine("    application publishes after reset: " &
                    afterReset.Counters.ApplicationPublishes.ToString())
                Console.WriteLine("    retained messages after reset    : " &
                    afterReset.RetainedMessages.Count.ToString() & " (unchanged)")

                ' -- Step 4: provoke and observe a recoverable diagnostic ---------
                ' A local listener that throws simulates a bug in application callback
                ' code. The broker contains the exception (so the broker keeps running)
                ' and reports it as a diagnostic event.
                Console.WriteLine()
                Console.WriteLine("  Registering a listener that deliberately throws, then publishing ...")
                failingListener = broker.Listen(ProbeTopic,
                    PlccomMqttBrokerQualityOfService.AtLeastOnce,
                    Sub(message) Throw New InvalidOperationException("simulated broker application listener failure"))

                Dim result As MqttBrokerPublishResult = broker.Publish(ProbeTopic, "probe",
                    PlccomMqttBrokerQualityOfService.AtLeastOnce)
                Console.WriteLine("    in-process listener failures reported by publish: " &
                    result.ApplicationListenerFailures.ToString())

                If Not listenerFailureReported.Wait(TimeSpan.FromSeconds(3)) Then
                    Throw New InvalidOperationException("The expected listener-failure diagnostic was not delivered.")
                End If
                Console.WriteLine("    broker still running: " & broker.IsRunning.ToString())

                Console.WriteLine()
                Console.WriteLine("  Success: state was observed safely and a failure was reported, not fatal.")
            Finally
                failingListener?.Close()
                broker.Stop()
                Console.WriteLine("  Broker stopped.")
            End Try
        End Using
    End Sub

    ''' <summary>
    ''' The diagnostic listener you implement. It prints every structured event and
    ''' signals when the expected listener-failure code arrives. An application
    ''' would forward the events to its logger or monitoring instead.
    ''' </summary>
    Private NotInheritable Class WorkshopDiagnosticListener
        Implements IPlccomMqttDiagnosticListener

        Private ReadOnly listenerFailureReported As ManualResetEventSlim

        Public Sub New(listenerFailureReported As ManualResetEventSlim)
            Me.listenerFailureReported = listenerFailureReported
        End Sub

        Public Sub OnDiagnosticEvent(diagnosticEvent As PlccomMqttDiagnosticEvent) Implements IPlccomMqttDiagnosticListener.OnDiagnosticEvent
            Console.WriteLine("    [diagnostic] " & diagnosticEvent.Severity.ToString() &
                " " & diagnosticEvent.Category & " " & diagnosticEvent.Code &
                " : " & diagnosticEvent.Message)
            If diagnosticEvent.Code = "BROKER_APPLICATION_LISTENER_FAILED" Then
                listenerFailureReported.Set()
            End If
        End Sub
    End Class

End Module

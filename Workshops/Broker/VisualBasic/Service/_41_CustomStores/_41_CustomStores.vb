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
Imports System.Collections.Generic
Imports System.Threading
Imports PLCcom.Mqtt.Broker

''' <summary>
''' Workshop 41 - Custom State Stores (Service)
'''
''' <para>WHAT THIS WORKSHOP SHOWS<br/>
''' How to move broker state - retained messages, sessions and offline queues -
''' out of memory and into durable storage that YOU control. You implement the
''' IPlccomMqttBrokerStore contract and the broker calls it to save and load
''' state. Restarting the broker with the same store recovers the retained
''' messages, which proves durability.</para>
'''
''' <para>WHEN YOU NEED THIS IN REAL APPLICATIONS<br/>
''' Production brokers that must survive a restart without losing retained state
''' or persistent sessions, and deployments with specific storage, backup or
''' encryption requirements the in-memory default cannot meet.</para>
'''
''' <para>MATCHING CLIENT<br/>
''' None specific; this is a broker capability. Any client that uses retained
''' messages or persistent sessions benefits from a durable store.</para>
'''
''' <para>MQTT TERMS USED HERE<br/>
''' - Custom store   : the application-provided persistence for broker state.<br/>
''' - Retained store : the part that persists retained messages.<br/>
''' - Session store  : the part that persists persistent-session state.</para>
'''
''' <para>RESPONSIBILITY AND PERFORMANCE<br/>
''' Store methods are called synchronously on broker protocol paths. Slow or
''' failing storage directly slows down or disrupts connected clients. The
''' application owns correctness, latency, thread-safety, backup and encryption.</para>
'''
''' <para>EXPECTED RESULT<br/>
''' A retained message saved through the store is recovered after the broker is
''' restarted with the same store.</para>
''' </summary>
Public Module _41_CustomStores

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

    Private Const RetainedTopic As String = "store/workshop/state"

    ''' <summary>Opens the console and runs the workshop.</summary>
    Public Sub Main()
        Console.OutputEncoding = System.Text.Encoding.UTF8
        Console.WriteLine("PLCcom MQTT Broker Workshop 41 - Custom State Stores")
        Console.WriteLine()
        Try
            Start()
        Catch ex As Exception
            Console.WriteLine()
            Console.WriteLine("  The custom-store scenario failed.")
            Console.WriteLine("  Technical detail: " & ex.Message)
        Finally
            Console.WriteLine()
            Console.Write("  Press ENTER to exit...")
            Console.ReadLine()
        End Try
    End Sub

    ''' <summary>Persists a retained message through a custom store and recovers it on restart.</summary>
    Public Sub Start()
        Console.WriteLine("╔════════════════════════════════════════════════════════════════════════════╗")
        Console.WriteLine("║  What this workshop demonstrates                                           ║")
        Console.WriteLine("║                                                                            ║")
        Console.WriteLine("║  Custom stores: move broker state (retained messages, sessions, offline    ║")
        Console.WriteLine("║  queues) from memory into your own durable storage.                        ║")
        Console.WriteLine("║                                                                            ║")
        Console.WriteLine("║  Implement IPlccomMqttBrokerStore and the broker calls it to save and load ║")
        Console.WriteLine("║  state. A restart with the same store recovers the retained messages.      ║")
        Console.WriteLine("║                                                                            ║")
        Console.WriteLine("║  Responsibility & performance: store methods run on broker protocol paths, ║")
        Console.WriteLine("║  so slow or failing storage directly slows down or disrupts clients. You   ║")
        Console.WriteLine("║  own correctness, latency, backup and encryption.                          ║")
        Console.WriteLine("║                                                                            ║")
        Console.WriteLine("║  Expected result: the retained message survives a broker restart.          ║")
        Console.WriteLine("╚════════════════════════════════════════════════════════════════════════════╝")
        Console.WriteLine()

        ' One store instance stands in for durable storage (a file or database in
        ' production). We reuse it across two broker lifetimes to show recovery.
        Dim store As New WorkshopStateStore()

        ' -- Step 1: first broker saves a retained message via the store ------
        ' WithStore(store) is the key call: it tells the broker to persist and
        ' load its state through your IPlccomMqttBrokerStore instead of memory.
        Console.WriteLine("  Starting broker #1 with the custom store ...")
        Dim firstBroker As PlccomMqttBroker = New PlccomMqttBrokerBuilder().WithLicense(LicenseUser, LicenseSerial).
            WithTcpPort(1883). ' standard MQTT port
            WithStore(store).
            Start()
        Try
            Console.WriteLine("  Publishing a retained message (this calls the store) ...")
            firstBroker.Publish(RetainedTopic, "state saved by the custom store",
                PlccomMqttBrokerQualityOfService.AtLeastOnce,
                True)
        Finally
            firstBroker.Stop()
        End Try
        Console.WriteLine("  Retained entries held by the store: " & store.RetainedCount.ToString())

        ' -- Step 2: second broker recovers state from the same store ---------
        ' On startup the broker calls LoadRetainedMessages() before accepting
        ' clients, so the retained value is available again immediately.
        Console.WriteLine()
        Console.WriteLine("  Starting broker #2 with the SAME store (simulating a restart) ...")
        Dim secondBroker As PlccomMqttBroker = New PlccomMqttBrokerBuilder().WithLicense(LicenseUser, LicenseSerial).
            WithTcpPort(1883). ' standard MQTT port
            WithStore(store).
            Start()
        Try
            Dim recovered As Integer = secondBroker.Admin.Snapshot().RetainedMessages.Count
            Console.WriteLine("  Retained messages recovered after restart: " & recovered.ToString())
            If recovered < 1 Then
                Throw New InvalidOperationException("The retained message was not recovered from the store.")
            End If
            Console.WriteLine()
            Console.WriteLine("  Success: broker state persisted and recovered through your own store.")
        Finally
            secondBroker.Stop()
        End Try
    End Sub

    ''' <summary>
    ''' A minimal in-memory implementation of the broker store contract, used only
    ''' to demonstrate the callbacks. A real store would write to a file or
    ''' database. Note the deliberate small latency: it stands in for real storage
    ''' I/O and is a reminder that these calls sit on broker protocol paths.
    ''' </summary>
    Private NotInheritable Class WorkshopStateStore
        Implements IPlccomMqttBrokerStore

        Private ReadOnly gate As New Object()
        Private ReadOnly retained As New Dictionary(Of String, PlccomMqttBrokerRetainedMessage)()
        Private ReadOnly sessions As New Dictionary(Of String, PlccomMqttBrokerSessionState)()

        Public ReadOnly Property RetainedCount As Integer
            Get
                SyncLock gate
                    Return retained.Count
                End SyncLock
            End Get
        End Property

        Public Function LoadRetainedMessages() As IReadOnlyList(Of PlccomMqttBrokerRetainedMessage) _
            Implements IPlccomMqttBrokerStore.LoadRetainedMessages
            SyncLock gate
                Return New List(Of PlccomMqttBrokerRetainedMessage)(retained.Values)
            End SyncLock
        End Function

        Public Sub SaveRetainedMessage(message As PlccomMqttBrokerRetainedMessage) _
            Implements IPlccomMqttBrokerStore.SaveRetainedMessage
            SimulateStorageLatency()
            SyncLock gate
                retained(message.TopicName) = message
            End SyncLock
            Console.WriteLine("    [store] saved retained '" & message.TopicName & "'")
        End Sub

        Public Sub RemoveRetainedMessage(topicName As String) _
            Implements IPlccomMqttBrokerStore.RemoveRetainedMessage
            SimulateStorageLatency()
            SyncLock gate
                retained.Remove(topicName)
            End SyncLock
        End Sub

        Public Function LoadSessions() As IReadOnlyList(Of PlccomMqttBrokerSessionState) _
            Implements IPlccomMqttBrokerStore.LoadSessions
            SyncLock gate
                Return New List(Of PlccomMqttBrokerSessionState)(sessions.Values)
            End SyncLock
        End Function

        Public Sub SaveSession(session As PlccomMqttBrokerSessionState) _
            Implements IPlccomMqttBrokerStore.SaveSession
            SimulateStorageLatency()
            SyncLock gate
                sessions(session.ClientIdentifier) = session
            End SyncLock
        End Sub

        Public Sub RemoveSession(clientIdentifier As String) _
            Implements IPlccomMqttBrokerStore.RemoveSession
            SimulateStorageLatency()
            SyncLock gate
                sessions.Remove(clientIdentifier)
            End SyncLock
        End Sub

        ' Stands in for real storage I/O. Because this runs on a broker protocol
        ' path, keeping it fast is a production requirement, not an optimization.
        Private Shared Sub SimulateStorageLatency()
            Thread.Sleep(2)
        End Sub
    End Class

End Module

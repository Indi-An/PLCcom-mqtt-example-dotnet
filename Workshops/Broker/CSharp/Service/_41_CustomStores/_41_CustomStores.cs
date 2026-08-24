// MIT License
// Copyright (c) Indi.An GmbH
//
// Permission is hereby granted, free of charge, to any person obtaining a copy
// of this software and associated documentation files (the "Software"), to deal
// in the Software without restriction, including without limitation the rights
// to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
// copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions:
//
// The above copyright notice and this permission notice shall be included in all
// copies or substantial portions of the Software.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
// AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
// SOFTWARE.

using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using PLCcom.Mqtt.Broker;

namespace PLCcom.Mqtt.Examples.Broker.Service;

/// <summary>
/// Workshop 41 - Custom State Stores (Service)
///
/// <para>WHAT THIS WORKSHOP SHOWS<br/>
/// How to move broker state - retained messages, sessions and offline queues -
/// out of memory and into durable storage that YOU control. You implement the
/// IPlccomMqttBrokerStore contract and the broker calls it to save and load
/// state. Restarting the broker with the same store recovers the retained
/// messages, which proves durability.</para>
///
/// <para>WHEN YOU NEED THIS IN REAL APPLICATIONS<br/>
/// Production brokers that must survive a restart without losing retained state
/// or persistent sessions, and deployments with specific storage, backup or
/// encryption requirements the in-memory default cannot meet.</para>
///
/// <para>MATCHING CLIENT<br/>
/// None specific; this is a broker capability. Any client that uses retained
/// messages or persistent sessions benefits from a durable store.</para>
///
/// <para>MQTT TERMS USED HERE<br/>
/// - Custom store   : the application-provided persistence for broker state.<br/>
/// - Retained store : the part that persists retained messages.<br/>
/// - Session store  : the part that persists persistent-session state.</para>
///
/// <para>RESPONSIBILITY AND PERFORMANCE<br/>
/// Store methods are called synchronously on broker protocol paths. Slow or
/// failing storage directly slows down or disrupts connected clients. The
/// application owns correctness, latency, thread-safety, backup and encryption.</para>
///
/// <para>EXPECTED RESULT<br/>
/// A retained message saved through the store is recovered after the broker is
/// restarted with the same store.</para>
/// </summary>
public static class _41_CustomStores
{
    // === YOUR PLCCOM LICENSE =================================================
    // Important !!!!!!!!!!!!!!!!!!
    // Enter your Username + Serial here! Please note: with blank fields the library runs
    // for 15 minutes during a debug session. Both values can also come
    // from configuration or an environment variable.
    // A broker (or broker+client) license is required.
    // Free trial license (14 days, uninterrupted): https://www.indi-an.com/en/plccom/mqtt/mqtt-download/
    private const string LicenseUser   = "";
    private const string LicenseSerial = "";
    // =========================================================================

    private const string RetainedTopic = "store/workshop/state";

    /// <summary>Opens the console and runs the workshop.</summary>
    public static void Main()
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        Console.WriteLine("PLCcom MQTT Broker Workshop 41 - Custom State Stores");
        Console.WriteLine();
        try
        {
            Start();
        }
        catch (Exception ex)
        {
            Console.WriteLine();
            Console.WriteLine("  The custom-store scenario failed.");
            Console.WriteLine("  Technical detail: " + ex.Message);
        }
        finally
        {
            Console.WriteLine();
            Console.Write("  Press ENTER to exit...");
            Console.ReadLine();
        }
    }

    /// <summary>Persists a retained message through a custom store and recovers it on restart.</summary>
    public static void Start()
    {
        Console.WriteLine("╔════════════════════════════════════════════════════════════════════════════╗");
        Console.WriteLine("║  What this workshop demonstrates                                           ║");
        Console.WriteLine("║                                                                            ║");
        Console.WriteLine("║  Custom stores: move broker state (retained messages, sessions, offline    ║");
        Console.WriteLine("║  queues) from memory into your own durable storage.                        ║");
        Console.WriteLine("║                                                                            ║");
        Console.WriteLine("║  Implement IPlccomMqttBrokerStore and the broker calls it to save and load ║");
        Console.WriteLine("║  state. A restart with the same store recovers the retained messages.      ║");
        Console.WriteLine("║                                                                            ║");
        Console.WriteLine("║  Responsibility & performance: store methods run on broker protocol paths, ║");
        Console.WriteLine("║  so slow or failing storage directly slows down or disrupts clients. You   ║");
        Console.WriteLine("║  own correctness, latency, backup and encryption.                          ║");
        Console.WriteLine("║                                                                            ║");
        Console.WriteLine("║  Expected result: the retained message survives a broker restart.          ║");
        Console.WriteLine("╚════════════════════════════════════════════════════════════════════════════╝");
        Console.WriteLine();

        // One store instance stands in for durable storage (a file or database in
        // production). We reuse it across two broker lifetimes to show recovery.
        WorkshopStateStore store = new WorkshopStateStore();

        // -- Step 1: first broker saves a retained message via the store ------
        // WithStore(store) is the key call: it tells the broker to persist and
        // load its state through your IPlccomMqttBrokerStore instead of memory.
        Console.WriteLine("  Starting broker #1 with the custom store ...");
        PlccomMqttBroker firstBroker = new PlccomMqttBrokerBuilder().WithLicense(LicenseUser, LicenseSerial)
            .WithTcpPort(1883) // standard MQTT port
            .WithStore(store)
            .Start();
        try
        {
            Console.WriteLine("  Publishing a retained message (this calls the store) ...");
            firstBroker.Publish(RetainedTopic, "state saved by the custom store",
                PlccomMqttBrokerQualityOfService.AtLeastOnce,
                retain: true);
        }
        finally
        {
            firstBroker.Stop();
        }
        Console.WriteLine("  Retained entries held by the store: " + store.RetainedCount);

        // -- Step 2: second broker recovers state from the same store ---------
        // On startup the broker calls LoadRetainedMessages() before accepting
        // clients, so the retained value is available again immediately.
        Console.WriteLine();
        Console.WriteLine("  Starting broker #2 with the SAME store (simulating a restart) ...");
        PlccomMqttBroker secondBroker = new PlccomMqttBrokerBuilder().WithLicense(LicenseUser, LicenseSerial)
            .WithTcpPort(1883) // standard MQTT port
            .WithStore(store)
            .Start();
        try
        {
            int recovered = secondBroker.Admin.Snapshot().RetainedMessages.Count;
            Console.WriteLine("  Retained messages recovered after restart: " + recovered);
            if (recovered < 1)
            {
                throw new InvalidOperationException("The retained message was not recovered from the store.");
            }
            Console.WriteLine();
            Console.WriteLine("  Success: broker state persisted and recovered through your own store.");
        }
        finally
        {
            secondBroker.Stop();
        }
    }

    /// <summary>
    /// A minimal in-memory implementation of the broker store contract, used only
    /// to demonstrate the callbacks. A real store would write to a file or
    /// database. Note the deliberate small latency: it stands in for real storage
    /// I/O and is a reminder that these calls sit on broker protocol paths.
    /// </summary>
    private sealed class WorkshopStateStore : IPlccomMqttBrokerStore
    {
        private readonly object gate = new object();
        private readonly Dictionary<string, PlccomMqttBrokerRetainedMessage> retained = new();
        private readonly Dictionary<string, PlccomMqttBrokerSessionState> sessions = new();

        public int RetainedCount
        {
            get { lock (gate) { return retained.Count; } }
        }

        public IReadOnlyList<PlccomMqttBrokerRetainedMessage> LoadRetainedMessages()
        {
            lock (gate)
            {
                return new List<PlccomMqttBrokerRetainedMessage>(retained.Values);
            }
        }

        public void SaveRetainedMessage(PlccomMqttBrokerRetainedMessage message)
        {
            SimulateStorageLatency();
            lock (gate)
            {
                retained[message.TopicName] = message;
            }
            Console.WriteLine("    [store] saved retained '" + message.TopicName + "'");
        }

        public void RemoveRetainedMessage(string topicName)
        {
            SimulateStorageLatency();
            lock (gate)
            {
                retained.Remove(topicName);
            }
        }

        public IReadOnlyList<PlccomMqttBrokerSessionState> LoadSessions()
        {
            lock (gate)
            {
                return new List<PlccomMqttBrokerSessionState>(sessions.Values);
            }
        }

        public void SaveSession(PlccomMqttBrokerSessionState session)
        {
            SimulateStorageLatency();
            lock (gate)
            {
                sessions[session.ClientIdentifier] = session;
            }
        }

        public void RemoveSession(string clientIdentifier)
        {
            SimulateStorageLatency();
            lock (gate)
            {
                sessions.Remove(clientIdentifier);
            }
        }

        // Stands in for real storage I/O. Because this runs on a broker protocol
        // path, keeping it fast is a production requirement, not an optimization.
        private static void SimulateStorageLatency()
        {
            Thread.Sleep(2);
        }
    }
}

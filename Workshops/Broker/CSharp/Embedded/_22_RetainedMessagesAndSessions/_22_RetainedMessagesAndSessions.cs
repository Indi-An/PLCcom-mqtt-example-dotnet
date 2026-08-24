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
using System.Threading;
using PLCcom.Mqtt.Broker;

namespace PLCcom.Mqtt.Examples.Broker.Embedded;

/// <summary>
/// Workshop 22 - Retained Messages and Sessions (Embedded)
///
/// <para>WHAT THIS WORKSHOP SHOWS<br/>
/// Broker-side state through the embedded API: a retained message is stored by
/// the broker and replayed to a listener that is registered only afterwards, and
/// publishing an empty retained payload clears it. Sessions and offline queues -
/// the other kind of broker state - are explained and pointed to the workshops
/// that show them live.</para>
///
/// <para>WHEN YOU NEED THIS IN REAL APPLICATIONS<br/>
/// Any "current status" topic: a dashboard or late-started component should see
/// the last known value immediately. The deletion pattern keeps the topic tree
/// clean when a device is decommissioned.</para>
///
/// <para>MATCHING CLIENT<br/>
/// Client Workshop 13 shows retained messages from the client side; Client
/// Workshop 31 shows persistent sessions. This workshop stays broker-only.</para>
///
/// <para>MQTT TERMS USED HERE<br/>
/// - Retained message : the broker keeps the last message per topic that was
///                      published with the retain flag and replays it to new
///                      subscribers (and new in-process listeners).<br/>
/// - Retained deletion: an empty retained payload removes the stored value.<br/>
/// - Session / queue  : per-client broker state for persistent sessions; QoS 1/2
///                      messages are queued while the client is offline.</para>
///
/// <para>EXPECTED RESULT<br/>
/// A listener registered AFTER the publish still receives the retained value
/// with retain=true; after deletion a further listener receives nothing.</para>
/// </summary>
public static class _22_RetainedMessagesAndSessions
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

    private const string StateTopic = "plant/line1/state";

    /// <summary>Opens the console and runs the workshop.</summary>
    public static void Main()
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        Console.WriteLine("PLCcom MQTT Broker Workshop 22 - Retained Messages and Sessions");
        Console.WriteLine();
        try
        {
            Start();
        }
        catch (Exception ex)
        {
            Console.WriteLine();
            Console.WriteLine("  The retained-state scenario failed.");
            Console.WriteLine("  Technical detail: " + ex.Message);
        }
        finally
        {
            Console.WriteLine();
            Console.Write("  Press ENTER to exit...");
            Console.ReadLine();
        }
    }

    /// <summary>Demonstrates retained replay and deletion through the embedded broker.</summary>
    public static void Start()
    {
        Console.WriteLine("╔════════════════════════════════════════════════════════════════════════════╗");
        Console.WriteLine("║  What this workshop demonstrates                                           ║");
        Console.WriteLine("║                                                                            ║");
        Console.WriteLine("║  Broker-side state: retained messages and (in explanation) sessions.       ║");
        Console.WriteLine("║                                                                            ║");
        Console.WriteLine("║  Retained: the broker stores the last value of a topic and replays it to   ║");
        Console.WriteLine("║  the next subscriber - even an in-process listener registered afterwards.  ║");
        Console.WriteLine("║  Publish an empty retained payload to clear it.                            ║");
        Console.WriteLine("║                                                                            ║");
        Console.WriteLine("║  Sessions/queued: for persistent clients the broker also keeps session     ║");
        Console.WriteLine("║  state and queues QoS 1/2 messages while they are offline (see Broker      ║");
        Console.WriteLine("║  Workshop 42 for counters, Client Workshop 31 for the client side).        ║");
        Console.WriteLine("║                                                                            ║");
        Console.WriteLine("║  Expected result: a listener registered AFTER the publish still receives   ║");
        Console.WriteLine("║  the retained value with retain=true; after deletion it receives nothing.  ║");
        Console.WriteLine("╚════════════════════════════════════════════════════════════════════════════╝");
        Console.WriteLine();

        PlccomMqttBroker broker = new PlccomMqttBrokerBuilder().WithLicense(LicenseUser, LicenseSerial)
            .WithTcpPort(1883) // standard MQTT port
            .Start();
        try
        {
            // -- Step 1: publish a retained value BEFORE anyone listens -------
            // Retained storage does not need a subscriber. This is how MQTT keeps
            // "last known state" available for whoever connects next.
            Console.WriteLine("  Publishing retained state before any listener exists ...");
            broker.Publish(StateTopic, "waiting-for-operator",
                PlccomMqttBrokerQualityOfService.AtLeastOnce,
                retain: true);

            // -- Step 2: a listener registered LATER still gets the value -----
            // Listen(filter, maxQoS, replayRetained: true, handler) asks the broker
            // to replay the stored retained value to this new in-process listener.
            Console.WriteLine("  Registering a listener afterwards; it should receive the retained value ...");
            using ManualResetEventSlim replay = new ManualResetEventSlim(false);
            MqttBrokerListenerHandle first = broker.Listen(StateTopic,
                PlccomMqttBrokerQualityOfService.AtLeastOnce,
                replayRetained: true,
                message =>
                {
                    Console.WriteLine("    replayed value : '" + message.GetPayloadText()
                        + "'  retain=" + message.Retain);
                    replay.Set();
                });
            try
            {
                if (!replay.Wait(TimeSpan.FromSeconds(3)))
                {
                    throw new InvalidOperationException("The retained value was not replayed to the new listener.");
                }
            }
            finally
            {
                first.Close();
            }

            // -- Step 3: delete the retained value (empty retained payload) ---
            Console.WriteLine();
            Console.WriteLine("  Deleting the retained value (empty retained payload) ...");
            broker.Publish(StateTopic, Array.Empty<byte>(),
                PlccomMqttBrokerQualityOfService.AtLeastOnce,
                retain: true);

            // -- Step 4: a further listener now receives nothing --------------
            Console.WriteLine("  Registering another listener; it should receive no retained value ...");
            using ManualResetEventSlim afterDelete = new ManualResetEventSlim(false);
            MqttBrokerListenerHandle second = broker.Listen(StateTopic,
                PlccomMqttBrokerQualityOfService.AtLeastOnce,
                replayRetained: true,
                message => afterDelete.Set());
            try
            {
                if (afterDelete.Wait(TimeSpan.FromMilliseconds(1500)))
                {
                    throw new InvalidOperationException("A deleted retained value must not be replayed.");
                }
                Console.WriteLine("    received nothing - retained state was cleared as expected.");
            }
            finally
            {
                second.Close();
            }

            // -- Note on sessions ----------------------------------------------
            // Sessions and offline queues are per-client broker state and are best
            // observed with real clients: see Client Workshop 31 for a persistent
            // session and Broker Workshop 42 for the broker's session/queue
            // counters in the admin snapshot.
            Console.WriteLine();
            Console.WriteLine("  Success: retained replay and deletion behaved as MQTT defines.");
            Console.WriteLine("  (Session state and offline queues: see Broker Workshop 42 / Client Workshop 31.)");
        }
        finally
        {
            broker.Stop();
            Console.WriteLine("  Broker stopped.");
        }
    }
}

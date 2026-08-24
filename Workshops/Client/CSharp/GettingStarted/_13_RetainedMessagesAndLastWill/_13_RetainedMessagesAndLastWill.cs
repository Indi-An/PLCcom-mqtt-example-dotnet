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
using PLCcom.Mqtt.Client;

namespace PLCcom.Mqtt.Examples.Client.GettingStarted;

/// <summary>
/// Workshop 13 - Retained Messages and Last Will (Getting Started)
///
/// <para>WHAT THIS WORKSHOP SHOWS<br/>
/// The two mechanisms MQTT offers to communicate state instead of just events:
/// a Retained Message (the broker keeps the last value of a topic) and a Last
/// Will (the broker announces that a client dropped off unexpectedly). The
/// workshop also shows how to DELETE a retained message and how a clean
/// disconnect suppresses the Will.</para>
///
/// <para>WHEN YOU NEED THIS IN REAL APPLICATIONS<br/>
/// Retained messages are ideal for "current status" topics (a machine state, a
/// configuration value) so a newly started dashboard sees the latest value
/// immediately instead of waiting for the next update. A Last Will gives other
/// participants a reliable "device X went offline" signal without polling.</para>
///
/// <para>BROKER FOR THIS WORKSHOP<br/>
/// This client workshop needs a running MQTT broker. Start Broker Workshop 11
/// (First Broker) first, or point BrokerEndpoint below at any MQTT broker of
/// your choice (for example a local Mosquitto). No broker is embedded here, so
/// a client-only PLCcom license is enough to run it. Override without editing
/// the file with PLCCOM_MQTT_WORKSHOP_ENDPOINT=mqtt://host:port .</para>
///
/// <para>MQTT TERMS USED HERE<br/>
/// - Retained Message : the broker stores the last message published to a topic
///                      with the retain flag set. Every new subscriber to that
///                      topic receives it immediately as the current value.<br/>
/// - Retained deletion: publishing a ZERO-LENGTH payload with the retain flag
///                      removes the stored value. This is the MQTT-defined way
///                      to clear retained state.<br/>
/// - Last Will        : a message the client hands to the broker during CONNECT.
///                      The broker publishes it only if the connection is lost
///                      WITHOUT a clean MQTT DISCONNECT (for example a crash or
///                      a cable pull). A clean Disconnect() suppresses it, so
///                      receivers can tell a planned shutdown from a failure.</para>
///
/// <para>HOW THIS WORKSHOP IS WRITTEN<br/>
/// Everything happens top-to-bottom inside Start(): every client is built and
/// connected right where it is used, and every result is checked in place with
/// a visible IsGood test. Nothing important is hidden in a helper method, so
/// you can read the whole retained/Will story without jumping around.</para>
///
/// <para>EXPECTED RESULT<br/>
/// A late subscriber receives the retained status value; after the retained
/// value is deleted a further subscriber receives nothing; and an observer
/// receives the Last Will after the watched client drops without disconnecting.</para>
/// </summary>
public static class _13_RetainedMessagesAndLastWill
{
    // === YOUR PLCCOM LICENSE =================================================
    // Important !!!!!!!!!!!!!!!!!!
    // Enter your Username + Serial here! Please note: with blank fields the library runs
    // for 15 minutes during a debug session. Both values can also come
    // from configuration or an environment variable.
    // A client-only license is sufficient for the client workshops.
    // Free trial license (14 days, uninterrupted): https://www.indi-an.com/en/plccom/mqtt/mqtt-download/
    private const string LicenseUser   = "";
    private const string LicenseSerial = "";
    // =========================================================================

    // === BROKER TO CONNECT TO ================================================
    // Start Broker Workshop 11, or change this to any MQTT broker you like
    // (for example mqtt://localhost:1883 for a local Mosquitto). The scheme must
    // be mqtt:// (plain TCP) or mqtts:// / ws:// / wss:// - not tcp:// .
    private const string BrokerEndpoint = "mqtt://localhost:1883";
    // =========================================================================

    private const string StatusTopic = "plccom/workshop/13/status";
    private const string WillTopic   = "plccom/workshop/13/lastwill";

    /// <summary>Opens the console and runs the workshop.</summary>
    public static void Main()
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        Console.WriteLine("PLCcom MQTT Workshop 13 - Retained Messages and Last Will");
        Console.WriteLine();
        try
        {
            Start();
        }
        catch (Exception ex)
        {
            Console.WriteLine();
            Console.WriteLine("  This workshop needs a running MQTT broker at " + ResolveBrokerEndpoint() + ".");
            Console.WriteLine("  Start Broker Workshop 11 (or a local Mosquitto) and run again.");
            Console.WriteLine("  Technical detail: " + ex.Message);
        }
        finally
        {
            Console.WriteLine();
            Console.Write("  Press ENTER to exit...");
            Console.ReadLine();
        }
    }

    /// <summary>
    /// Executes the actual MQTT example flow. This method deliberately throws on
    /// failure so an automated smoke check can detect a broken example; the
    /// friendly, customer-facing error handling lives in <see cref="Main"/>.
    /// </summary>
    public static void Start()
    {
        // The explanation is the very first thing in the flow, written out in
        // full so anyone reading this source understands the workshop at a glance.
        Console.WriteLine("╔════════════════════════════════════════════════════════════════════════════╗");
        Console.WriteLine("║  What this workshop demonstrates                                           ║");
        Console.WriteLine("║                                                                            ║");
        Console.WriteLine("║  Retained messages and the Last Will - two ways MQTT remembers state.      ║");
        Console.WriteLine("║                                                                            ║");
        Console.WriteLine("║  Retained: the broker keeps the LAST message on a topic and hands it to    ║");
        Console.WriteLine("║  every new subscriber at once. Publish an empty payload to clear it.       ║");
        Console.WriteLine("║                                                                            ║");
        Console.WriteLine("║  Last Will: a message the broker sends automatically if a client drops     ║");
        Console.WriteLine("║  WITHOUT a clean disconnect. A clean disconnect suppresses the Will.       ║");
        Console.WriteLine("║                                                                            ║");
        Console.WriteLine("║  Expected result: a late subscriber gets the retained value; after         ║");
        Console.WriteLine("║  deletion it gets nothing; the Will fires on an ungraceful close.          ║");
        Console.WriteLine("╚════════════════════════════════════════════════════════════════════════════╝");
        Console.WriteLine();

        Console.WriteLine("  Broker endpoint : " + ResolveBrokerEndpoint());
        Console.WriteLine();

        // =====================================================================
        // Part A: Retained messages (set, read by a LATE subscriber, delete)
        // =====================================================================
        Console.WriteLine("  === Part A: Retained messages ===");

        // -- Step A1: build + connect the publisher, then publish a retained value
        // The client is built with the same builder shape as Workshop 11 and
        // connected right here; the CONNECT result is checked in place. WithRetain()
        // tells the broker to remember this exact message as the current value of
        // StatusTopic and replay it to every future subscriber.
        Console.WriteLine("  Connecting the status publisher and storing a retained value ...");
        PlccomMqttClient publisher = new PlccomMqttClientBuilder().WithLicense(LicenseUser, LicenseSerial)
            .WithIdentifier("plccom-workshop-13-status-publisher")
            .WithEndpoint(ResolveBrokerEndpoint())
            .UseMqtt311()
            .WithKeepAliveSeconds(30)
            .Build();
        try
        {
            PlccomMqttConnectResult publisherConnect = publisher.Connect();
            if (!publisherConnect.IsGood)
            {
                throw new InvalidOperationException("CONNECT (publisher) failed: "
                    + publisherConnect.Quality + " - " + publisherConnect.Message);
            }

            Console.WriteLine("  Publishing retained status 'online' to " + StatusTopic);
            PlccomMqttPublishResult retainedPublish = publisher.CreatePublishBuilder(StatusTopic, "online")
                .WithQos1()
                .WithRetain()
                .Send();
            if (!retainedPublish.IsGood)
            {
                throw new InvalidOperationException("retained PUBLISH failed: "
                    + retainedPublish.Quality + " - " + retainedPublish.Message);
            }

            // -- Step A2: a LATE subscriber still receives the retained value --
            // This subscriber connects only NOW, after the message was published.
            // Thanks to the retained flag it still receives the current value
            // immediately, and the received message carries the retain flag.
            Console.WriteLine("  A late subscriber connects and subscribes ...");
            PlccomMqttClient lateSubscriber = new PlccomMqttClientBuilder().WithLicense(LicenseUser, LicenseSerial)
                .WithIdentifier("plccom-workshop-13-late-subscriber")
                .WithEndpoint(ResolveBrokerEndpoint())
                .UseMqtt311()
                .WithKeepAliveSeconds(30)
                .Build();
            try
            {
                PlccomMqttConnectResult lateConnect = lateSubscriber.Connect();
                if (!lateConnect.IsGood)
                {
                    throw new InvalidOperationException("CONNECT (late subscriber) failed: "
                        + lateConnect.Quality + " - " + lateConnect.Message);
                }
                PlccomMqttSubscribeResult lateSubscribe = lateSubscriber.CreateSubscribeBuilder(StatusTopic).WithQos1().Send();
                if (!lateSubscribe.IsGood)
                {
                    throw new InvalidOperationException("SUBSCRIBE (late subscriber) failed: "
                        + lateSubscribe.Quality + " - " + lateSubscribe.Message);
                }
                PlccomMqttMessage retained = lateSubscriber.Receive(3000);
                if (retained == null)
                {
                    throw new InvalidOperationException("The retained status was not delivered to the late subscriber.");
                }
                Console.WriteLine("    received: '" + retained.GetPayloadText()
                    + "'  retain flag=" + retained.Retain);
            }
            finally
            {
                lateSubscriber.Dispose();
            }

            // -- Step A3: delete the retained value ---------------------------
            // Publishing a ZERO-LENGTH payload with the retain flag is the MQTT
            // way to clear the stored value. After this, new subscribers get
            // nothing until a fresh value is published.
            Console.WriteLine("  Deleting the retained value (empty retained publish) ...");
            PlccomMqttPublishResult deletion = publisher.CreatePublishBuilder(StatusTopic, Array.Empty<byte>())
                .WithQos1()
                .WithRetain()
                .Send();
            if (!deletion.IsGood)
            {
                throw new InvalidOperationException("retained deletion PUBLISH failed: "
                    + deletion.Quality + " - " + deletion.Message);
            }

            // -- Step A4: a further subscriber now receives nothing -----------
            Console.WriteLine("  Another subscriber connects and should receive no retained value ...");
            PlccomMqttClient afterDeletion = new PlccomMqttClientBuilder().WithLicense(LicenseUser, LicenseSerial)
                .WithIdentifier("plccom-workshop-13-after-deletion")
                .WithEndpoint(ResolveBrokerEndpoint())
                .UseMqtt311()
                .WithKeepAliveSeconds(30)
                .Build();
            try
            {
                PlccomMqttConnectResult afterConnect = afterDeletion.Connect();
                if (!afterConnect.IsGood)
                {
                    throw new InvalidOperationException("CONNECT (after-deletion subscriber) failed: "
                        + afterConnect.Quality + " - " + afterConnect.Message);
                }
                PlccomMqttSubscribeResult afterSubscribe = afterDeletion.CreateSubscribeBuilder(StatusTopic).WithQos1().Send();
                if (!afterSubscribe.IsGood)
                {
                    throw new InvalidOperationException("SUBSCRIBE (after-deletion subscriber) failed: "
                        + afterSubscribe.Quality + " - " + afterSubscribe.Message);
                }
                PlccomMqttMessage shouldBeNull = afterDeletion.Receive(1500);
                if (shouldBeNull != null)
                {
                    throw new InvalidOperationException("A deleted retained value must not be replayed.");
                }
                Console.WriteLine("    received: nothing - retained state was cleared as expected.");
            }
            finally
            {
                afterDeletion.Dispose();
            }
        }
        finally
        {
            publisher.Dispose();
        }

        Console.WriteLine();

        // =====================================================================
        // Part B: Last Will (fires on ungraceful drop, suppressed on clean close)
        // =====================================================================
        Console.WriteLine("  === Part B: Last Will ===");

        // -- Step B1: an observer subscribes to the Will topic ----------------
        // The observer represents a supervision system that wants to know when a
        // device disappears unexpectedly. It is built and connected right here.
        Console.WriteLine("  Connecting the observer that watches " + WillTopic + " ...");
        PlccomMqttClient observer = new PlccomMqttClientBuilder().WithLicense(LicenseUser, LicenseSerial)
            .WithIdentifier("plccom-workshop-13-will-observer")
            .WithEndpoint(ResolveBrokerEndpoint())
            .UseMqtt311()
            .WithKeepAliveSeconds(30)
            .Build();
        try
        {
            PlccomMqttConnectResult observerConnect = observer.Connect();
            if (!observerConnect.IsGood)
            {
                throw new InvalidOperationException("CONNECT (observer) failed: "
                    + observerConnect.Quality + " - " + observerConnect.Message);
            }
            PlccomMqttSubscribeResult observerSubscribe = observer.CreateSubscribeBuilder(WillTopic).WithQos1().Send();
            if (!observerSubscribe.IsGood)
            {
                throw new InvalidOperationException("SUBSCRIBE (observer) failed: "
                    + observerSubscribe.Quality + " - " + observerSubscribe.Message);
            }

            // -- Step B2: a client connects WITH a Last Will, then drops hard --
            // The Will is handed to the broker during CONNECT via
            // CreateWillBuilder(...).Done(). Dispose() then shuts the socket WITHOUT
            // sending an MQTT DISCONNECT, which looks to the broker exactly like a
            // crash - the trigger for it to publish the Will.
            Console.WriteLine("  A watched client connects with a Last Will and is dropped ungracefully ...");
            PlccomMqttClient watched = new PlccomMqttClientBuilder().WithLicense(LicenseUser, LicenseSerial)
                .WithIdentifier("plccom-workshop-13-watched-device")
                .WithEndpoint(ResolveBrokerEndpoint())
                .UseMqtt311()
                .WithKeepAliveSeconds(30)
                .CreateWillBuilder(WillTopic, "device lost connection unexpectedly")
                .WithQos1()
                .Done()
                .Build();
            PlccomMqttConnectResult watchedConnect = watched.Connect();
            if (!watchedConnect.IsGood)
            {
                throw new InvalidOperationException("CONNECT (watched device) failed: "
                    + watchedConnect.Quality + " - " + watchedConnect.Message);
            }
            watched.Dispose(); // socket close, no DISCONNECT -> the broker fires the Will

            PlccomMqttMessage will = observer.Receive(3000);
            if (will == null)
            {
                throw new InvalidOperationException("The broker did not publish the Last Will after an ungraceful drop.");
            }
            Console.WriteLine("    observer received the Will: '" + will.GetPayloadText() + "'");

            // -- Step B3: a clean disconnect must NOT trigger a Will ----------
            // The same setup, but this time we call Disconnect(), which sends a
            // proper MQTT DISCONNECT. The broker then discards the Will, so a
            // planned shutdown does not raise a false "device lost" alarm.
            Console.WriteLine("  Now a client disconnects cleanly; no Will must be published ...");
            PlccomMqttClient graceful = new PlccomMqttClientBuilder().WithLicense(LicenseUser, LicenseSerial)
                .WithIdentifier("plccom-workshop-13-graceful-device")
                .WithEndpoint(ResolveBrokerEndpoint())
                .UseMqtt311()
                .WithKeepAliveSeconds(30)
                .CreateWillBuilder(WillTopic, "this Will should never be seen")
                .WithQos1()
                .Done()
                .Build();
            PlccomMqttConnectResult gracefulConnect = graceful.Connect();
            if (!gracefulConnect.IsGood)
            {
                throw new InvalidOperationException("CONNECT (graceful device) failed: "
                    + gracefulConnect.Quality + " - " + gracefulConnect.Message);
            }
            graceful.Disconnect(); // clean DISCONNECT -> the broker discards the Will
            graceful.Dispose();

            PlccomMqttMessage noWill = observer.Receive(1500);
            if (noWill != null)
            {
                throw new InvalidOperationException("A clean disconnect must suppress the Last Will.");
            }
            Console.WriteLine("    no Will received - a clean disconnect suppressed it as expected.");

            Console.WriteLine();
            Console.WriteLine("  Success: retained state and Last Will both behaved as MQTT defines.");
        }
        finally
        {
            observer.Dispose();
        }
    }

    // Small private helper, kept inside this same workshop class on purpose: it
    // only resolves the broker endpoint (constant, or an optional environment
    // variable override for automation). It carries no MQTT learning logic.
    private static string ResolveBrokerEndpoint()
    {
        return Environment.GetEnvironmentVariable("PLCCOM_MQTT_WORKSHOP_ENDPOINT") ?? BrokerEndpoint;
    }
}

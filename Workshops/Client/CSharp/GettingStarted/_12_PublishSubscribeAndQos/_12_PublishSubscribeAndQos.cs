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
/// Workshop 12 - Publish, Subscribe and Quality of Service (Getting Started)
///
/// <para>WHAT THIS WORKSHOP SHOWS<br/>
/// How to choose the right delivery guarantee (QoS 0, 1 or 2) for a publish,
/// and how a single subscription with a wildcard Topic Filter can receive
/// messages from many different Topic Names at once.</para>
///
/// <para>WHEN YOU NEED THIS IN REAL APPLICATIONS<br/>
/// Almost always. Telemetry that may be re-sent often uses QoS 0, normal
/// application data uses QoS 1, and commands that must not be duplicated use
/// QoS 2. Wildcards let one consumer subscribe to a whole branch of topics
/// (for example every sensor of a machine) with a single subscription.</para>
///
/// <para>BROKER FOR THIS WORKSHOP<br/>
/// This client workshop needs a running MQTT broker. Start Broker Workshop 11
/// (First Broker) first, or point BrokerEndpoint below at any MQTT broker of
/// your choice (for example a local Mosquitto). No broker is embedded here, so
/// a client-only PLCcom license is enough to run it. Override without editing
/// the file with PLCCOM_MQTT_WORKSHOP_ENDPOINT=mqtt://host:port .</para>
///
/// <para>MQTT TERMS USED HERE<br/>
/// - QoS 0 (at most once)  : "fire and forget". Fast and cheap, but the
///                           message can be lost and is never re-sent.<br/>
/// - QoS 1 (at least once) : the broker acknowledges the message, so it is not
///                           lost, but a duplicate is possible after a retry.<br/>
/// - QoS 2 (exactly once)  : a four-part handshake guarantees the message is
///                           delivered once and only once. Highest overhead.<br/>
/// - Topic wildcards       : in a Topic Filter, '+' matches exactly one level
///                           and '#' matches the rest of the topic tree. A
///                           Topic Name used for publishing never has wildcards.<br/>
/// - Delivered QoS         : the QoS a subscriber actually receives is the
///                           minimum of the publish QoS and the subscription
///                           QoS. Here we subscribe with QoS 2 so each message
///                           is delivered at exactly the QoS it was published.</para>
///
/// <para>EXPECTED RESULT<br/>
/// Three messages published to different topics with QoS 0, 1 and 2 all arrive
/// through one "#" subscription, each printed with its own delivered QoS.</para>
/// </summary>
public static class _12_PublishSubscribeAndQos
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

    /// <summary>Opens the console and runs the workshop.</summary>
    public static void Main()
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        Console.WriteLine("PLCcom MQTT Workshop 12 - Publish, Subscribe and QoS");
        Console.WriteLine();
        try
        {
            Start();
        }
        catch (Exception ex)
        {
            // The most common reason a customer sees a failure here is simply
            // that no broker is running yet at BrokerEndpoint. Give a friendly
            // hint instead of only a stack trace.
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
        Console.WriteLine("║  How to choose a Quality of Service (QoS) level and how topic              ║");
        Console.WriteLine("║  wildcards let one subscription receive many topics.                       ║");
        Console.WriteLine("║                                                                            ║");
        Console.WriteLine("║  QoS 0 = at most once  (fire and forget, may be lost).                     ║");
        Console.WriteLine("║  QoS 1 = at least once (guaranteed, but duplicates possible).              ║");
        Console.WriteLine("║  QoS 2 = exactly once  (guaranteed, no duplicates, most overhead).         ║");
        Console.WriteLine("║                                                                            ║");
        Console.WriteLine("║  A Topic Filter may use wildcards: + (one level), # (all levels).          ║");
        Console.WriteLine("║  Delivered QoS = min(publish QoS, subscription QoS).                       ║");
        Console.WriteLine("║                                                                            ║");
        Console.WriteLine("║  Expected result: three messages on different topics arrive through        ║");
        Console.WriteLine("║  one '#' subscription, each shown with its own QoS level.                  ║");
        Console.WriteLine("╚════════════════════════════════════════════════════════════════════════════╝");
        Console.WriteLine();

        // One wildcard Topic Filter that covers the whole workshop 12 topic tree.
        // '#' at the end matches every remaining topic level, so this single
        // subscription receives all three publications below regardless of their
        // exact Topic Name.
        const string topicFilter = "plccom/workshop/12/#";

        Console.WriteLine("  Broker endpoint : " + ResolveBrokerEndpoint());
        Console.WriteLine();

        // -- Step 1: build and connect the client -----------------------------
        // We use MQTT 3.1.1 here; it supports all three QoS levels just like
        // MQTT 5. The license and endpoint are visible at the top of this file.
        PlccomMqttClient client = new PlccomMqttClientBuilder().WithLicense(LicenseUser, LicenseSerial)
            .WithIdentifier("plccom-workshop-12")
            .WithEndpoint(ResolveBrokerEndpoint())
            .UseMqtt311()
            .WithKeepAliveSeconds(30)
            .Build();

        try
        {
            Console.WriteLine("  Connecting ...");
            PlccomMqttConnectResult connectResult = client.Connect();
            if (!connectResult.IsGood)
            {
                throw new InvalidOperationException("CONNECT failed: "
                    + connectResult.Quality + " - " + connectResult.Message);
            }
            Console.WriteLine("  Connected. Negotiated protocol: "
                + connectResult.NegotiatedProtocolVersion);

            // -- Step 2: subscribe to the wildcard filter with QoS 2 ----------
            // We grant QoS 2 for the subscription so the broker may deliver each
            // message at the QoS it was published with. If we subscribed with
            // QoS 0 instead, even a QoS 2 publish would be delivered as QoS 0,
            // because the delivered QoS is the minimum of the two.
            Console.WriteLine("  Subscribing to Topic Filter: " + topicFilter + " (max QoS 2)");
            PlccomMqttSubscribeResult subscribeResult = client.CreateSubscribeBuilder(topicFilter)
                .WithQos2()
                .Send();
            if (!subscribeResult.IsGood)
            {
                throw new InvalidOperationException("SUBSCRIBE failed: "
                    + subscribeResult.Quality + " - " + subscribeResult.Message);
            }

            // -- Step 3: publish three messages at QoS 0, 1 and 2 -------------
            // Each message goes to a different Topic Name, but all of them match
            // the single wildcard filter above. The QoS is a property of the
            // publish, chosen per message to fit its reliability needs - so the
            // three publishes are written out here in full, each with its explicit
            // WithQos0() / WithQos1() / WithQos2() and its result checked in place.
            Console.WriteLine();
            Console.WriteLine("  Publishing three messages with different QoS levels:");

            PlccomMqttPublishResult qos0Result = client.CreatePublishBuilder("plccom/workshop/12/sensor/temperature", "21.4 degC")
                .WithQos0()   // at most once - fire and forget
                .Send();
            if (!qos0Result.IsGood)
            {
                throw new InvalidOperationException("PUBLISH (QoS 0) failed: "
                    + qos0Result.Quality + " - " + qos0Result.Message);
            }
            Console.WriteLine("    published QoS 0 to Topic Name plccom/workshop/12/sensor/temperature");

            PlccomMqttPublishResult qos1Result = client.CreatePublishBuilder("plccom/workshop/12/sensor/humidity", "48 %")
                .WithQos1()   // at least once - guaranteed, duplicates possible
                .Send();
            if (!qos1Result.IsGood)
            {
                throw new InvalidOperationException("PUBLISH (QoS 1) failed: "
                    + qos1Result.Quality + " - " + qos1Result.Message);
            }
            Console.WriteLine("    published QoS 1 to Topic Name plccom/workshop/12/sensor/humidity");

            PlccomMqttPublishResult qos2Result = client.CreatePublishBuilder("plccom/workshop/12/command/restart", "restart-now")
                .WithQos2()   // exactly once - guaranteed, no duplicates
                .Send();
            if (!qos2Result.IsGood)
            {
                throw new InvalidOperationException("PUBLISH (QoS 2) failed: "
                    + qos2Result.Quality + " - " + qos2Result.Message);
            }
            Console.WriteLine("    published QoS 2 to Topic Name plccom/workshop/12/command/restart");

            // -- Step 4: receive all three through the one subscription --------
            // Because all three Topic Names match "plccom/workshop/12/#", the same
            // subscription delivers every message. The order is not guaranteed, so
            // we simply collect up to three and print each with its delivered QoS.
            Console.WriteLine();
            Console.WriteLine("  Receiving through the single wildcard subscription:");
            int receivedCount = 0;
            for (int i = 0; i < 3; i++)
            {
                PlccomMqttMessage received = client.Receive(3000);
                if (received == null)
                {
                    break;
                }
                Console.WriteLine("    topic=" + received.TopicName
                    + "  QoS=" + received.QualityOfService
                    + "  payload=" + received.GetPayloadText());
                receivedCount++;
            }

            Console.WriteLine();
            if (receivedCount == 3)
            {
                Console.WriteLine("  Success: all three messages arrived through one '#' subscription.");
            }
            else
            {
                // A QoS 0 message may legitimately be dropped by a broker under
                // load; anything else usually points to a configuration problem.
                Console.WriteLine("  Note: received " + receivedCount
                    + " of 3 messages. QoS 0 may be dropped; QoS 1/2 should always arrive.");
            }
        }
        finally
        {
            // -- Step 5: clean shutdown ---------------------------------------
            client.Dispose();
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

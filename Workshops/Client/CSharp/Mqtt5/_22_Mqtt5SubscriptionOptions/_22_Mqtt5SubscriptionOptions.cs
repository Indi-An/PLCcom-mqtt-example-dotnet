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

namespace PLCcom.Mqtt.Examples.Client.Mqtt5;

/// <summary>
/// Workshop 22 - MQTT 5 Subscription Options (MQTT 5)
///
/// <para>WHAT THIS WORKSHOP SHOWS<br/>
/// The MQTT 5 options that are chosen at SUBSCRIBE time and change what a
/// subscriber receives: Subscription Identifier, No Local, Retain As Published
/// and (explained in comments) Retain Handling. These options let applications
/// build clean event flows without inventing custom fields inside the payload.</para>
///
/// <para>WHEN YOU NEED THIS IN REAL APPLICATIONS<br/>
/// No Local avoids feedback loops when one client both publishes and subscribes
/// on related topics. Subscription Identifiers help a client with several
/// overlapping subscriptions know which one caused a message. Retain As
/// Published lets a receiver tell remembered state from live updates.</para>
///
/// <para>BROKER FOR THIS WORKSHOP<br/>
/// This client workshop needs a running MQTT 5 broker. Start Broker Workshop 11
/// (First Broker) first, or point BrokerEndpoint below at any MQTT 5 broker of
/// your choice (for example a local Mosquitto). No broker is embedded here, so
/// a client-only PLCcom license is enough. Override with
/// PLCCOM_MQTT_WORKSHOP_ENDPOINT=mqtt://host:port .</para>
///
/// <para>MQTT TERMS USED HERE<br/>
/// - Subscription Identifier : an integer the subscriber assigns to a
///                             subscription. The broker echoes it on every
///                             message delivered because of that subscription.<br/>
/// - No Local                : the broker does not deliver a client its own
///                             publications through that subscription.<br/>
/// - Retain As Published     : the broker keeps the retain flag exactly as the
///                             publisher set it, instead of clearing it on live
///                             delivery.<br/>
/// - Retain Handling         : controls whether retained messages are replayed
///                             when the subscription is created
///                             (WithRetainHandlingSendAtSubscribe / ...IfNew /
///                             WithRetainHandlingDoNotSend).</para>
///
/// <para>HOW THIS WORKSHOP IS WRITTEN<br/>
/// The three parts run one after another, top-to-bottom inside Start(). Every
/// client is built and connected where it is used, and every SUBSCRIBE/PUBLISH
/// result is checked in place with a visible IsGood test - nothing important
/// is tucked away in a helper method.</para>
///
/// <para>EXPECTED RESULT<br/>
/// The console shows the Subscription Identifier echoed back, a self-message
/// suppressed by No Local while another client's message still arrives, and the
/// retain flag preserved only for the Retain-As-Published subscriber.</para>
/// </summary>
public static class _22_Mqtt5SubscriptionOptions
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
    // Start Broker Workshop 11, or change this to any MQTT 5 broker you like.
    // The scheme must be mqtt:// / mqtts:// / ws:// / wss:// - not tcp:// .
    private const string BrokerEndpoint = "mqtt://localhost:1883";
    // =========================================================================

    /// <summary>Opens the console and runs the workshop.</summary>
    public static void Main()
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        Console.WriteLine("PLCcom MQTT Workshop 22 - MQTT 5 Subscription Options");
        Console.WriteLine();
        try
        {
            Start();
        }
        catch (Exception ex)
        {
            Console.WriteLine();
            Console.WriteLine("  This workshop needs a running MQTT 5 broker at " + ResolveBrokerEndpoint() + ".");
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

    /// <summary>Executes the MQTT 5 subscription-option flow.</summary>
    public static void Start()
    {
        Console.WriteLine("╔════════════════════════════════════════════════════════════════════════════╗");
        Console.WriteLine("║  What this workshop demonstrates                                           ║");
        Console.WriteLine("║                                                                            ║");
        Console.WriteLine("║  MQTT 5 subscription options - flags chosen when you SUBSCRIBE.            ║");
        Console.WriteLine("║                                                                            ║");
        Console.WriteLine("║  Subscription Identifier: a number the broker echoes on every message      ║");
        Console.WriteLine("║                           that matched this subscription.                  ║");
        Console.WriteLine("║  No Local               : do not deliver a client its own publications.    ║");
        Console.WriteLine("║  Retain As Published    : keep the retain flag exactly as the publisher    ║");
        Console.WriteLine("║                           set it, instead of clearing it.                  ║");
        Console.WriteLine("║  Retain Handling        : control whether retained messages are replayed   ║");
        Console.WriteLine("║                           at subscribe time (explained in comments).       ║");
        Console.WriteLine("║                                                                            ║");
        Console.WriteLine("║  Expected result: each option changes what the subscriber receives, and    ║");
        Console.WriteLine("║  the console shows the difference.                                         ║");
        Console.WriteLine("╚════════════════════════════════════════════════════════════════════════════╝");
        Console.WriteLine();

        Console.WriteLine("  Broker endpoint : " + ResolveBrokerEndpoint());
        Console.WriteLine();

        // =====================================================================
        // Part A: Subscription Identifier
        // =====================================================================
        Console.WriteLine("  === Part A: Subscription Identifier ===");
        const string subIdTopic = "plccom/workshop/22/subid";

        // Build and connect one MQTT 5 client for this part.
        PlccomMqttClient subIdClient = new PlccomMqttClientBuilder().WithLicense(LicenseUser, LicenseSerial)
            .WithIdentifier("plccom-workshop-22-subid")
            .WithEndpoint(ResolveBrokerEndpoint())
            .UseMqtt5()
            .WithKeepAliveSeconds(30)
            .Build();
        try
        {
            PlccomMqttConnectResult subIdConnect = subIdClient.Connect();
            if (!subIdConnect.IsGood)
            {
                throw new InvalidOperationException("CONNECT (subid client) failed: "
                    + subIdConnect.Quality + " - " + subIdConnect.Message);
            }

            // The identifier 77 is our own label for this subscription. The broker
            // attaches it to every message delivered because of this subscribe.
            PlccomMqttSubscribeResult subIdSubscribe = subIdClient.CreateSubscribeBuilder(subIdTopic)
                .WithQos1()
                .WithSubscriptionIdentifier(77)
                .Send();
            if (!subIdSubscribe.IsGood)
            {
                throw new InvalidOperationException("SUBSCRIBE (subid) failed: "
                    + subIdSubscribe.Quality + " - " + subIdSubscribe.Message);
            }

            PlccomMqttPublishResult subIdPublish = subIdClient.CreatePublishBuilder(subIdTopic, "hello").WithQos1().Send();
            if (!subIdPublish.IsGood)
            {
                throw new InvalidOperationException("PUBLISH (subid) failed: "
                    + subIdPublish.Quality + " - " + subIdPublish.Message);
            }

            PlccomMqttMessage subIdReceived = subIdClient.Receive(3000);
            if (subIdReceived == null)
            {
                throw new InvalidOperationException("No message received for the Subscription Identifier demo.");
            }
            Console.WriteLine("    delivered subscription identifiers: ["
                + string.Join(", ", subIdReceived.SubscriptionIdentifiers) + "] (expected [77])");
        }
        finally
        {
            subIdClient.Dispose();
        }

        Console.WriteLine();

        // =====================================================================
        // Part B: No Local (two clients - one publishes its own topic, one other)
        // =====================================================================
        Console.WriteLine("  === Part B: No Local ===");
        const string noLocalTopic = "plccom/workshop/22/nolocal";

        PlccomMqttClient self = new PlccomMqttClientBuilder().WithLicense(LicenseUser, LicenseSerial)
            .WithIdentifier("plccom-workshop-22-self")
            .WithEndpoint(ResolveBrokerEndpoint())
            .UseMqtt5()
            .WithKeepAliveSeconds(30)
            .Build();
        PlccomMqttClient other = new PlccomMqttClientBuilder().WithLicense(LicenseUser, LicenseSerial)
            .WithIdentifier("plccom-workshop-22-other")
            .WithEndpoint(ResolveBrokerEndpoint())
            .UseMqtt5()
            .WithKeepAliveSeconds(30)
            .Build();
        try
        {
            PlccomMqttConnectResult selfConnect = self.Connect();
            if (!selfConnect.IsGood)
            {
                throw new InvalidOperationException("CONNECT (self) failed: "
                    + selfConnect.Quality + " - " + selfConnect.Message);
            }
            PlccomMqttConnectResult otherConnect = other.Connect();
            if (!otherConnect.IsGood)
            {
                throw new InvalidOperationException("CONNECT (other) failed: "
                    + otherConnect.Quality + " - " + otherConnect.Message);
            }

            // With No Local, the broker will not send this client its OWN messages
            // on this subscription - a simple way to avoid echo/feedback loops.
            PlccomMqttSubscribeResult noLocalSubscribe = self.CreateSubscribeBuilder(noLocalTopic).WithQos1().WithNoLocal().Send();
            if (!noLocalSubscribe.IsGood)
            {
                throw new InvalidOperationException("SUBSCRIBE (no local) failed: "
                    + noLocalSubscribe.Quality + " - " + noLocalSubscribe.Message);
            }

            // The client publishes to the same topic it subscribed to. Because of
            // No Local, it must NOT receive this message back.
            PlccomMqttPublishResult selfPublish = self.CreatePublishBuilder(noLocalTopic, "my own message").WithQos1().Send();
            if (!selfPublish.IsGood)
            {
                throw new InvalidOperationException("PUBLISH (self) failed: "
                    + selfPublish.Quality + " - " + selfPublish.Message);
            }
            PlccomMqttMessage ownEcho = self.Receive(600);
            if (ownEcho != null)
            {
                throw new InvalidOperationException("No Local should have suppressed the client's own message.");
            }
            Console.WriteLine("    own message: suppressed by No Local (as expected)");

            // A different client publishes the same topic. No Local only filters
            // the SAME client, so this message must still arrive.
            PlccomMqttPublishResult otherPublish = other.CreatePublishBuilder(noLocalTopic, "message from another client").WithQos1().Send();
            if (!otherPublish.IsGood)
            {
                throw new InvalidOperationException("PUBLISH (other) failed: "
                    + otherPublish.Quality + " - " + otherPublish.Message);
            }
            PlccomMqttMessage external = self.Receive(3000);
            if (external == null)
            {
                throw new InvalidOperationException("No Local must not suppress another client's message.");
            }
            Console.WriteLine("    other client's message: received '" + external.GetPayloadText() + "'");
        }
        finally
        {
            other.Dispose();
            self.Dispose();
        }

        Console.WriteLine();

        // =====================================================================
        // Part C: Retain As Published (a normal and a retain-as-published sub)
        // =====================================================================
        Console.WriteLine("  === Part C: Retain As Published ===");
        const string rapTopic = "plccom/workshop/22/retain-as-published";

        PlccomMqttClient normalSub = new PlccomMqttClientBuilder().WithLicense(LicenseUser, LicenseSerial)
            .WithIdentifier("plccom-workshop-22-normal")
            .WithEndpoint(ResolveBrokerEndpoint())
            .UseMqtt5()
            .WithKeepAliveSeconds(30)
            .Build();
        PlccomMqttClient rapSub = new PlccomMqttClientBuilder().WithLicense(LicenseUser, LicenseSerial)
            .WithIdentifier("plccom-workshop-22-rap")
            .WithEndpoint(ResolveBrokerEndpoint())
            .UseMqtt5()
            .WithKeepAliveSeconds(30)
            .Build();
        PlccomMqttClient publisher = new PlccomMqttClientBuilder().WithLicense(LicenseUser, LicenseSerial)
            .WithIdentifier("plccom-workshop-22-publisher")
            .WithEndpoint(ResolveBrokerEndpoint())
            .UseMqtt5()
            .WithKeepAliveSeconds(30)
            .Build();
        try
        {
            PlccomMqttConnectResult normalConnect = normalSub.Connect();
            if (!normalConnect.IsGood)
            {
                throw new InvalidOperationException("CONNECT (normal subscriber) failed: "
                    + normalConnect.Quality + " - " + normalConnect.Message);
            }
            PlccomMqttConnectResult rapConnect = rapSub.Connect();
            if (!rapConnect.IsGood)
            {
                throw new InvalidOperationException("CONNECT (retain-as-published subscriber) failed: "
                    + rapConnect.Quality + " - " + rapConnect.Message);
            }
            PlccomMqttConnectResult publisherConnect = publisher.Connect();
            if (!publisherConnect.IsGood)
            {
                throw new InvalidOperationException("CONNECT (publisher) failed: "
                    + publisherConnect.Quality + " - " + publisherConnect.Message);
            }

            // Normally, when a live (already subscribed) client receives a message,
            // the broker clears the retain flag. Retain As Published keeps it set,
            // so this subscriber can still tell the message was published retained.
            // (Retain Handling, by contrast, would control whether OLD retained
            //  messages are replayed at subscribe time - not shown separately here.)
            PlccomMqttSubscribeResult normalSubscribe = normalSub.CreateSubscribeBuilder(rapTopic).WithQos1().Send();
            if (!normalSubscribe.IsGood)
            {
                throw new InvalidOperationException("SUBSCRIBE (normal) failed: "
                    + normalSubscribe.Quality + " - " + normalSubscribe.Message);
            }
            PlccomMqttSubscribeResult rapSubscribe = rapSub.CreateSubscribeBuilder(rapTopic).WithQos1().WithRetainAsPublished().Send();
            if (!rapSubscribe.IsGood)
            {
                throw new InvalidOperationException("SUBSCRIBE (retain as published) failed: "
                    + rapSubscribe.Quality + " - " + rapSubscribe.Message);
            }

            PlccomMqttPublishResult retainedLive = publisher.CreatePublishBuilder(rapTopic, "live retained value")
                .WithQos1()
                .WithRetain()
                .Send();
            if (!retainedLive.IsGood)
            {
                throw new InvalidOperationException("PUBLISH (retained live) failed: "
                    + retainedLive.Quality + " - " + retainedLive.Message);
            }

            PlccomMqttMessage normal = normalSub.Receive(3000);
            PlccomMqttMessage rap = rapSub.Receive(3000);
            if (normal == null || rap == null)
            {
                throw new InvalidOperationException("Both subscribers should receive the live retained publish.");
            }
            Console.WriteLine("    normal subscriber retain flag           : " + normal.Retain
                + " (expected False)");
            Console.WriteLine("    retain-as-published subscriber retain fl: " + rap.Retain
                + " (expected True)");

            Console.WriteLine();
            Console.WriteLine("  Success: subscription options changed delivery exactly as MQTT 5 defines.");
        }
        finally
        {
            publisher.Dispose();
            rapSub.Dispose();
            normalSub.Dispose();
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

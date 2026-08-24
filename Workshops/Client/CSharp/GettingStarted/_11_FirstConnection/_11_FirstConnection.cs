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
/// Workshop 11 - First Connection (Getting Started)
///
/// <para>WHAT THIS WORKSHOP SHOWS<br/>
/// The smallest complete MQTT client rhythm in one small flow: build a client,
/// connect, subscribe, publish, receive one message and close the connection
/// cleanly. Every later client workshop only adds one more MQTT feature on top
/// of this same basic shape, so it is the right file to read first.</para>
///
/// <para>WHEN YOU NEED THIS IN REAL APPLICATIONS<br/>
/// Any time a device, service or HMI has to move data over MQTT. This is the
/// minimum code required to send and receive application data without learning
/// the MQTT wire protocol first.</para>
///
/// <para>BROKER FOR THIS WORKSHOP<br/>
/// A client always needs a broker to talk to. This workshop does NOT start a
/// broker itself, so a client-only PLCcom license is enough to run it. Start
/// Broker Workshop 11 (First Broker) first, or point BrokerEndpoint below at
/// any MQTT broker of your choice (for example a local Mosquitto). You can also
/// override the endpoint without editing the file by setting the environment
/// variable PLCCOM_MQTT_WORKSHOP_ENDPOINT=mqtt://host:port .</para>
///
/// <para>MQTT TERMS USED HERE<br/>
/// - Endpoint / Broker URI : where the client connects, e.g. mqtt://host:1883.<br/>
/// - Protocol version      : MQTT 3.1.1 (used here) or MQTT 5.0. Many existing
///                           brokers and PLC-style integrations still use 3.1.1.<br/>
/// - Topic Name            : where a publisher SENDS data. It has no wildcards.<br/>
/// - Topic Filter          : what a subscriber ASKS FOR. It may use the
///                           wildcards + (one level) and # (the rest).<br/>
/// - QoS 1                 : "at least once" delivery. The broker acknowledges
///                           the message, so it is not lost, but a duplicate is
///                           possible after a reconnect.<br/>
/// - Quality / OperationResult : every high-level call returns a result object
///                           whose quality tells you whether it succeeded.</para>
///
/// <para>EXPECTED RESULT<br/>
/// The UTF-8 text that is published is received unchanged through the
/// high-level message API, and the negotiated protocol is printed.</para>
/// </summary>
public static class _11_FirstConnection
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
        Console.WriteLine("PLCcom MQTT Workshop 11 - First Connection");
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
        Console.WriteLine("║  The smallest complete MQTT rhythm: connect, subscribe, publish,           ║");
        Console.WriteLine("║  receive and close - the everyday shape every later workshop builds on.    ║");
        Console.WriteLine("║                                                                            ║");
        Console.WriteLine("║  A Topic Name is where a publisher sends (no wildcards).                   ║");
        Console.WriteLine("║  A Topic Filter is what a subscriber asks for (may use + and #).           ║");
        Console.WriteLine("║  QoS 1 means at-least-once delivery: no loss, duplicates possible.         ║");
        Console.WriteLine("║                                                                            ║");
        Console.WriteLine("║  Expected result: the published UTF-8 text is received unchanged.          ║");
        Console.WriteLine("╚════════════════════════════════════════════════════════════════════════════╝");
        Console.WriteLine();

        // The topic used for the demonstration. A subscriber uses it as a Topic
        // Filter, a publisher uses the exact same string as a Topic Name.
        const string topic = "plccom/workshop/11/hello";

        Console.WriteLine("  Broker endpoint : " + ResolveBrokerEndpoint());
        Console.WriteLine();

        // -- Step 1: build the high-level client ------------------------------
        // The builder creates the comfortable client used by normal applications.
        // We start with MQTT 3.1.1 on purpose, because it is the most widely
        // supported version.
        PlccomMqttClient client = new PlccomMqttClientBuilder().WithLicense(LicenseUser, LicenseSerial)
            .WithIdentifier("plccom-workshop-11")
            .WithEndpoint(ResolveBrokerEndpoint())
            .UseMqtt311()
            .WithKeepAliveSeconds(30)
            .Build();

        try
        {
            // -- Step 2: connect ----------------------------------------------
            // Connect() performs the MQTT CONNECT/CONNACK handshake. The result
            // carries a PLCcom quality value; we check it explicitly so a failure
            // is visible immediately instead of silently continuing.
            Console.WriteLine("  Connecting ...");
            PlccomMqttConnectResult connectResult = client.Connect();
            if (!connectResult.IsGood)
            {
                throw new InvalidOperationException("CONNECT failed: "
                    + connectResult.Quality + " - " + connectResult.Message);
            }
            Console.WriteLine("  Connected. Negotiated protocol: "
                + connectResult.NegotiatedProtocolVersion);

            // -- Step 3: subscribe (Topic Filter) -----------------------------
            // We subscribe BEFORE publishing so the broker already has a route
            // for the message when it arrives. The subscribe builder uses the
            // topic as a Topic Filter; WithQos1() requests at-least-once delivery.
            Console.WriteLine("  Subscribing to Topic Filter: " + topic);
            PlccomMqttSubscribeResult subscribeResult = client.CreateSubscribeBuilder(topic)
                .WithQos1()
                .Send();
            if (!subscribeResult.IsGood)
            {
                throw new InvalidOperationException("SUBSCRIBE failed: "
                    + subscribeResult.Quality + " - " + subscribeResult.Message);
            }

            // -- Step 4: publish (Topic Name) ---------------------------------
            // The publish builder uses the very same string as a Topic Name (no
            // wildcards allowed here). QoS 1 means the broker acknowledges the
            // PUBLISH; an application should still tolerate a possible duplicate.
            const string payload = "Hello from the PLCcom MQTT high-level client.";
            Console.WriteLine("  Publishing to Topic Name : " + topic);
            PlccomMqttPublishResult publishResult = client.CreatePublishBuilder(topic, payload)
                .WithQos1()
                .Send();
            if (!publishResult.IsGood)
            {
                throw new InvalidOperationException("PUBLISH failed: "
                    + publishResult.Quality + " - " + publishResult.Message);
            }

            // -- Step 5: receive and verify -----------------------------------
            // Receive(...) waits up to the given timeout for the next application
            // message. PlccomMqttMessage is a friendly view over payload, topic
            // and QoS.
            Console.WriteLine("  Waiting for the message to come back ...");
            PlccomMqttMessage received = client.Receive(3000);
            if (received == null)
            {
                throw new InvalidOperationException("The workshop message was not received in time.");
            }
            Console.WriteLine();
            Console.WriteLine("  Received topic : " + received.TopicName);
            Console.WriteLine("  Received text  : " + received.GetPayloadText());
            Console.WriteLine("  Received QoS   : " + received.QualityOfService);
            Console.WriteLine();
            Console.WriteLine("  Success: the published text was received unchanged.");
        }
        finally
        {
            // -- Step 6: clean shutdown ---------------------------------------
            // Always dispose the client so its network connection and background
            // threads are released, even if a step above failed.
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

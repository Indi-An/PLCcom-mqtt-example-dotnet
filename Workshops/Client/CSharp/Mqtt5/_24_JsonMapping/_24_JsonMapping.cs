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
/// Workshop 24 - JSON Mapping (MQTT 5)
///
/// <para>WHAT THIS WORKSHOP SHOWS<br/>
/// How to send a .NET object as a JSON payload and read it back as the same
/// type. MQTT itself only transports bytes; PublishJson(...) serializes an
/// object to UTF-8 JSON and marks it as application/json, and GetPayloadJson(...)
/// turns the received payload back into a .NET object. Topic, QoS and MQTT 5
/// metadata stay fully visible - only the payload conversion is done for you.</para>
///
/// <para>WHEN YOU NEED THIS IN REAL APPLICATIONS<br/>
/// Almost every real application sends structured data (a measurement record, a
/// command with parameters, a status object). JSON keeps that data readable and
/// interoperable with any MQTT peer, while this convenience keeps the .NET side
/// free of manual serialization boilerplate.</para>
///
/// <para>BROKER FOR THIS WORKSHOP<br/>
/// This client workshop needs a running MQTT 5 broker. Start Broker Workshop 11
/// (First Broker) first, or point BrokerEndpoint below at any MQTT 5 broker of
/// your choice (for example a local Mosquitto). No broker is embedded here, so
/// a client-only PLCcom license is enough. Override with
/// PLCCOM_MQTT_WORKSHOP_ENDPOINT=mqtt://host:port .</para>
///
/// <para>MQTT TERMS USED HERE<br/>
/// - JSON payload  : the message body is JSON text; MQTT does not care about the
///                   format, it only carries the bytes.<br/>
/// - Content Type  : PublishJson(...) sets application/json so any receiver can
///                   recognize the format without parsing the topic name.<br/>
/// - Payload Format: the payload is marked as UTF-8 text.</para>
///
/// <para>EXPECTED RESULT<br/>
/// The MotorState object that is published arrives as an equal MotorState object
/// on the receiving side, and the Content Type reads application/json.</para>
/// </summary>
public static class _24_JsonMapping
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

    private const string Topic = "plccom/workshop/24/motor-state";

    /// <summary>Opens the console and runs the workshop.</summary>
    public static void Main()
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        Console.WriteLine("PLCcom MQTT Workshop 24 - JSON Mapping");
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

    /// <summary>Publishes a .NET object as JSON and reads it back as the same type.</summary>
    public static void Start()
    {
        Console.WriteLine("╔════════════════════════════════════════════════════════════════════════════╗");
        Console.WriteLine("║  What this workshop demonstrates                                           ║");
        Console.WriteLine("║                                                                            ║");
        Console.WriteLine("║  JSON mapping - a convenience for sending .NET objects as JSON payloads.   ║");
        Console.WriteLine("║                                                                            ║");
        Console.WriteLine("║  MQTT itself only transports bytes. PublishJson(...) serializes a .NET     ║");
        Console.WriteLine("║  object to UTF-8 JSON and marks it as application/json; the receiver turns ║");
        Console.WriteLine("║  the payload back into the same type with GetPayloadJson(...).             ║");
        Console.WriteLine("║                                                                            ║");
        Console.WriteLine("║  The topic, QoS and MQTT 5 metadata stay fully visible - only the payload  ║");
        Console.WriteLine("║  conversion is done for you.                                               ║");
        Console.WriteLine("║                                                                            ║");
        Console.WriteLine("║  Expected result: the object that is published arrives as an equal object. ║");
        Console.WriteLine("╚════════════════════════════════════════════════════════════════════════════╝");
        Console.WriteLine();

        Console.WriteLine("  Broker endpoint : " + ResolveBrokerEndpoint());
        Console.WriteLine();

        PlccomMqttClient client = new PlccomMqttClientBuilder().WithLicense(LicenseUser, LicenseSerial)
            .WithIdentifier("plccom-workshop-24")
            .WithEndpoint(ResolveBrokerEndpoint())
            .UseMqtt5()
            .WithKeepAliveSeconds(30)
            .Build();

        try
        {
            // -- Step 1: connect and subscribe --------------------------------
            PlccomMqttConnectResult connectResult = client.Connect();
            if (!connectResult.IsGood)
            {
                throw new InvalidOperationException("CONNECT failed: "
                    + connectResult.Quality + " - " + connectResult.Message);
            }
            PlccomMqttSubscribeResult subscribeResult = client.CreateSubscribeBuilder(Topic).WithQos1().Send();
            if (!subscribeResult.IsGood)
            {
                throw new InvalidOperationException("SUBSCRIBE failed: "
                    + subscribeResult.Quality + " - " + subscribeResult.Message);
            }

            // -- Step 2: publish a .NET object as JSON ------------------------
            // PublishJson(...) serializes the object with System.Text.Json and
            // sets Content Type application/json for us. No manual ToString or
            // byte handling is needed.
            MotorState sent = new MotorState("Motor A", true, 1480);
            Console.WriteLine("  Publishing object as JSON: " + sent);
            PlccomMqttPublishResult publishResult = client.PublishJson(Topic, sent);
            if (!publishResult.IsGood)
            {
                throw new InvalidOperationException("PUBLISH failed: "
                    + publishResult.Quality + " - " + publishResult.Message);
            }

            // -- Step 3: receive and deserialize back into the same type ------
            PlccomMqttMessage received = client.Receive(3000);
            if (received == null)
            {
                throw new InvalidOperationException("The JSON message was not received in time.");
            }
            MotorState back = received.GetPayloadJson<MotorState>();

            Console.WriteLine();
            Console.WriteLine("    content type  : " + received.ContentType);
            Console.WriteLine("    raw JSON bytes: " + received.GetPayloadText());
            Console.WriteLine("    as object     : " + back);
            Console.WriteLine();
            Console.WriteLine("  Success: the published object was received as an equal .NET object.");
        }
        finally
        {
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

    /// <summary>
    /// A tiny data-transfer record used only to demonstrate JSON mapping. It is a
    /// plain .NET record with properties; System.Text.Json serializes and restores it.
    /// </summary>
    private sealed record MotorState(string Name, bool Running, int Rpm);
}

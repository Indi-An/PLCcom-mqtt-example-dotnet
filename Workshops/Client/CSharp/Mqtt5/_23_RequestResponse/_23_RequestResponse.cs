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
using System.Text;
using PLCcom.Mqtt.Client;

namespace PLCcom.Mqtt.Examples.Client.Mqtt5;

/// <summary>
/// Workshop 23 - Request / Response (MQTT 5)
///
/// <para>WHAT THIS WORKSHOP SHOWS<br/>
/// How to do a request/response exchange over MQTT. MQTT is publish/subscribe,
/// so request/response is a convention built from two MQTT 5 properties: a
/// Response Topic (where the answer should go) and Correlation Data (an id that
/// lets the requester match an answer to its question). The high-level request
/// builder wraps this into a single blocking operation.</para>
///
/// <para>WHEN YOU NEED THIS IN REAL APPLICATIONS<br/>
/// Command/acknowledge and query/answer patterns: ask a device for its status,
/// send a command and wait for the result, all while staying interoperable with
/// any standard MQTT 5 client or broker.</para>
///
/// <para>BROKER FOR THIS WORKSHOP<br/>
/// This client workshop needs a running MQTT 5 broker. Start Broker Workshop 11
/// (First Broker) first, or point BrokerEndpoint below at any MQTT 5 broker of
/// your choice (for example a local Mosquitto). No broker is embedded here, so
/// a client-only PLCcom license is enough. Override with
/// PLCCOM_MQTT_WORKSHOP_ENDPOINT=mqtt://host:port .<br/><br/>
/// The responder in this workshop is a SECOND, fully visible MQTT client. This
/// is deliberate: the other side of a request/response is itself just an
/// ordinary MQTT client, and nothing important is hidden in a helper.</para>
///
/// <para>MQTT TERMS USED HERE<br/>
/// - Response Topic   : an MQTT 5 property naming the topic where the reply
///                      should be published.<br/>
/// - Correlation Data : opaque bytes the requester chooses. The responder must
///                      copy them into the reply so the requester can match the
///                      answer to the original request.<br/>
/// - Request builder  : the high-level convenience that publishes the request,
///                      subscribes to the response topic and returns the
///                      matching reply as one operation.</para>
///
/// <para>EXPECTED RESULT<br/>
/// The requester receives exactly the reply that carries its Correlation Data.</para>
/// </summary>
public static class _23_RequestResponse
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

    private const string RequestTopic  = "plccom/workshop/23/status/request";
    private const string ResponseTopic = "plccom/workshop/23/status/response";

    /// <summary>Opens the console and runs the workshop.</summary>
    public static void Main()
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        Console.WriteLine("PLCcom MQTT Workshop 23 - Request / Response");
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

    /// <summary>Runs one complete request/response round trip between two clients.</summary>
    public static void Start()
    {
        Console.WriteLine("╔════════════════════════════════════════════════════════════════════════════╗");
        Console.WriteLine("║  What this workshop demonstrates                                           ║");
        Console.WriteLine("║                                                                            ║");
        Console.WriteLine("║  Request/response over MQTT - a convention, not a new packet type.         ║");
        Console.WriteLine("║                                                                            ║");
        Console.WriteLine("║  The requester publishes with a Response Topic (where to reply) and        ║");
        Console.WriteLine("║  Correlation Data (an id so the answer can be matched to the question).    ║");
        Console.WriteLine("║  A responder copies the Correlation Data into its reply on the Response    ║");
        Console.WriteLine("║  Topic. The high-level request builder wraps this into one operation.      ║");
        Console.WriteLine("║                                                                            ║");
        Console.WriteLine("║  Here the responder is a second, fully visible MQTT client - no hidden     ║");
        Console.WriteLine("║  helper - so you can see both sides of the exchange.                       ║");
        Console.WriteLine("║                                                                            ║");
        Console.WriteLine("║  Expected result: the requester receives exactly the reply for its id.     ║");
        Console.WriteLine("╚════════════════════════════════════════════════════════════════════════════╝");
        Console.WriteLine();

        Console.WriteLine("  Broker endpoint : " + ResolveBrokerEndpoint());
        Console.WriteLine();

        // Two ordinary MQTT 5 clients: one asks, one answers. Both are built and
        // connected right here, and each CONNECT result is checked in place.
        PlccomMqttClient requester = new PlccomMqttClientBuilder().WithLicense(LicenseUser, LicenseSerial)
            .WithIdentifier("plccom-workshop-23-requester")
            .WithEndpoint(ResolveBrokerEndpoint())
            .UseMqtt5()
            .WithKeepAliveSeconds(30)
            .Build();
        PlccomMqttClient responder = new PlccomMqttClientBuilder().WithLicense(LicenseUser, LicenseSerial)
            .WithIdentifier("plccom-workshop-23-responder")
            .WithEndpoint(ResolveBrokerEndpoint())
            .UseMqtt5()
            .WithKeepAliveSeconds(30)
            .Build();
        try
        {
            PlccomMqttConnectResult requesterConnect = requester.Connect();
            if (!requesterConnect.IsGood)
            {
                throw new InvalidOperationException("CONNECT (requester) failed: "
                    + requesterConnect.Quality + " - " + requesterConnect.Message);
            }
            PlccomMqttConnectResult responderConnect = responder.Connect();
            if (!responderConnect.IsGood)
            {
                throw new InvalidOperationException("CONNECT (responder) failed: "
                    + responderConnect.Quality + " - " + responderConnect.Message);
            }

            // -- Step 1: the responder listens for requests -------------------
            // It subscribes to the request topic and, for each request, replies
            // on the message's Response Topic, copying back the Correlation Data.
            // This is exactly what any MQTT 5 request/response service must do.
            Console.WriteLine("  Responder subscribes to " + RequestTopic + " and will answer each request.");
            responder.CreateSubscribeBuilder(RequestTopic)
                .WithQos1()
                .OnMessage(message =>
                {
                    string replyTo = message.ResponseTopic;
                    if (replyTo == null)
                    {
                        // A request without a Response Topic cannot be answered.
                        return;
                    }
                    // Publish the answer on the requested Response Topic and
                    // copy the Correlation Data so the requester can match it.
                    responder.CreatePublishBuilder(replyTo, "status = RUNNING")
                        .WithQos1()
                        .WithPayloadFormatUtf8()
                        .WithCorrelationData(message.CorrelationData)
                        .Send();
                })
                .Send();

            // -- Step 2: the requester sends a request and waits for the reply -
            // The request builder publishes the request (with Response Topic and
            // Correlation Data), subscribes to the response topic for us, waits
            // up to the timeout and returns the matching reply as one result.
            Console.WriteLine("  Requester sends a request and waits for the correlated reply ...");
            PlccomMqttRequestResponseResult result = requester.CreateRequestBuilder(RequestTopic, "what is your status?")
                .WithResponseTopic(ResponseTopic)
                .WithCorrelationData(Encoding.UTF8.GetBytes("request-0001"))
                .WithQos1()
                .WithResponseQos1()
                .WithTimeoutMillis(3000)
                .Send();
            if (!result.IsGood)
            {
                throw new InvalidOperationException("Request failed: "
                    + result.Quality + " - " + result.Message);
            }

            Console.WriteLine();
            Console.WriteLine("    reply payload  : " + result.Response.GetPayloadText());
            Console.WriteLine();
            Console.WriteLine("  Success: the correlated response was received via one request builder call.");
        }
        finally
        {
            responder.Dispose();
            requester.Dispose();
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

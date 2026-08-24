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

namespace PLCcom.Mqtt.Examples.Client.Resilience;

/// <summary>
/// Workshop 31 - Sessions, Reconnect and Lifecycle (Resilience)
///
/// <para>WHAT THIS WORKSHOP SHOWS<br/>
/// How a client keeps working across connection loss. A persistent session
/// (Clean Start = false plus a Session Expiry) lets the broker remember the
/// client's subscriptions and queue QoS 1/2 messages while it is offline. When
/// the client reconnects with the SAME Client Identifier it resumes the session
/// and receives the queued messages. Lifecycle handlers report connection
/// state changes, and automatic reconnect can retry a lost connection for you.</para>
///
/// <para>WHEN YOU NEED THIS IN REAL APPLICATIONS<br/>
/// Field devices and services on unreliable networks (mobile, plant Wi-Fi) that
/// must not miss important messages during a short outage, and applications that
/// need to react to connect/disconnect events (update a status LED, pause work).</para>
///
/// <para>BROKER FOR THIS WORKSHOP<br/>
/// This client workshop needs a running MQTT 5 broker with a stable address (a
/// persistent session must survive a reconnect to the same endpoint). Start
/// Broker Workshop 11 (First Broker) first, or point BrokerEndpoint below at
/// any MQTT 5 broker of your choice (for example a local Mosquitto). No broker
/// is embedded here, so a client-only PLCcom license is enough. Override with
/// PLCCOM_MQTT_WORKSHOP_ENDPOINT=mqtt://host:port .</para>
///
/// <para>MQTT TERMS USED HERE<br/>
/// - Clean Start          : when false, the broker keeps (or resumes) the
///                          session for this Client Identifier.<br/>
/// - Session Expiry       : how long the broker keeps the session after the
///                          connection closes.<br/>
/// - Offline queue        : QoS 1/2 messages the broker stores for a persistent
///                          session while the client is disconnected.<br/>
/// - Lifecycle handlers   : OnConnected / OnDisconnected notifications, plus
///                          OnReconnectFailed when automatic reconnect gives up.<br/>
/// - Automatic reconnect  : the client re-establishes a lost connection using a
///                          bounded backoff (WithAutomaticReconnect()).</para>
///
/// <para>EXPECTED RESULT<br/>
/// Lifecycle handlers print the connect and disconnect events, and a message
/// published while the subscriber is offline is delivered after it reconnects
/// with the same Client Identifier.</para>
/// </summary>
public static class _31_SessionsReconnectAndLifecycle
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

    // The Client Identifier is the key to the stored session. Reconnecting with
    // the same id is what resumes the persistent session.
    private const string SessionClientId = "plccom-workshop-31-device";
    private const string Topic = "plccom/workshop/31/offline";

    /// <summary>Opens the console and runs the workshop.</summary>
    public static void Main()
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        Console.WriteLine("PLCcom MQTT Workshop 31 - Sessions, Reconnect and Lifecycle");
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

    /// <summary>Demonstrates lifecycle handlers and a persistent-session offline queue.</summary>
    public static void Start()
    {
        Console.WriteLine("╔════════════════════════════════════════════════════════════════════════════╗");
        Console.WriteLine("║  What this workshop demonstrates                                           ║");
        Console.WriteLine("║                                                                            ║");
        Console.WriteLine("║  How a client survives connection loss: sessions, reconnect, lifecycle.    ║");
        Console.WriteLine("║                                                                            ║");
        Console.WriteLine("║  Clean Start = false plus a Session Expiry keeps the broker's memory of    ║");
        Console.WriteLine("║  your subscriptions, so QoS 1/2 messages are queued while you are offline. ║");
        Console.WriteLine("║  Reconnect with the SAME Client Identifier to resume the session and       ║");
        Console.WriteLine("║  receive the queued messages.                                              ║");
        Console.WriteLine("║                                                                            ║");
        Console.WriteLine("║  Lifecycle handlers (OnConnected / OnDisconnected) tell the application    ║");
        Console.WriteLine("║  when the connection state changes. WithAutomaticReconnect() retries.      ║");
        Console.WriteLine("║                                                                            ║");
        Console.WriteLine("║  Expected result: a message published while offline is delivered after     ║");
        Console.WriteLine("║  reconnecting with the same client id.                                     ║");
        Console.WriteLine("╚════════════════════════════════════════════════════════════════════════════╝");
        Console.WriteLine();

        Console.WriteLine("  Broker endpoint : " + ResolveBrokerEndpoint());
        Console.WriteLine();

        // -- Step 1: open a persistent session and subscribe ------------------
        // The session settings that matter are written out in full here:
        // WithCleanStart(false) plus a Session Expiry keep the session,
        // WithAutomaticReconnect() would retry a lost connection, and the
        // lifecycle handlers print connection state changes.
        Console.WriteLine("  Opening a persistent session (cleanStart=false, sessionExpiry=60s) ...");
        PlccomMqttClient first = new PlccomMqttClientBuilder().WithLicense(LicenseUser, LicenseSerial)
            .WithIdentifier(SessionClientId)
            .WithEndpoint(ResolveBrokerEndpoint())
            .UseMqtt5()
            .WithCleanStart(false)                 // keep/resume the session
            .WithSessionExpirySeconds(60)          // survive up to 60 s offline
            .WithAutomaticReconnect()              // retry a lost connection
            .WithKeepAliveSeconds(30)
            .OnConnected(context => Console.WriteLine("    [lifecycle] connected"))
            .OnDisconnected(context => Console.WriteLine("    [lifecycle] disconnected"))
            .OnReconnectFailed(context => Console.WriteLine("    [lifecycle] automatic reconnect finally gave up"))
            .Build();
        PlccomMqttConnectResult firstConnect = first.Connect();
        if (!firstConnect.IsGood)
        {
            throw new InvalidOperationException("CONNECT (first session) failed: "
                + firstConnect.Quality + " - " + firstConnect.Message);
        }
        first.CreateSubscribeBuilder(Topic).WithQos1().Send();
        Console.WriteLine("  Subscribed. Now disconnecting to simulate going offline ...");
        // A clean disconnect keeps the session (it does not delete it); the broker
        // will queue matching QoS 1/2 messages until we return.
        first.Disconnect();
        first.Dispose();

        // -- Step 2: publish while the subscriber is offline ------------------
        Console.WriteLine();
        Console.WriteLine("  A publisher sends a QoS 1 message while the subscriber is offline ...");
        PlccomMqttClient publisher = new PlccomMqttClientBuilder().WithLicense(LicenseUser, LicenseSerial)
            .WithIdentifier("plccom-workshop-31-publisher")
            .WithEndpoint(ResolveBrokerEndpoint())
            .UseMqtt5()
            .WithKeepAliveSeconds(30)
            .Build();
        PlccomMqttConnectResult publisherConnect = publisher.Connect();
        if (!publisherConnect.IsGood)
        {
            throw new InvalidOperationException("CONNECT (publisher) failed: "
                + publisherConnect.Quality + " - " + publisherConnect.Message);
        }
        publisher.CreatePublishBuilder(Topic, "queued while the subscriber was offline")
            .WithQos1()
            .WithPayloadFormatUtf8()
            .Send();
        publisher.Dispose();

        // -- Step 3: reconnect with the SAME client id and drain the queue ----
        Console.WriteLine();
        Console.WriteLine("  Reconnecting with the same Client Identifier to resume the session ...");
        // Same builder as the first connection - reconnecting with the SAME
        // Client Identifier and WithCleanStart(false) is what resumes the session.
        PlccomMqttClient second = new PlccomMqttClientBuilder().WithLicense(LicenseUser, LicenseSerial)
            .WithIdentifier(SessionClientId)
            .WithEndpoint(ResolveBrokerEndpoint())
            .UseMqtt5()
            .WithCleanStart(false)
            .WithSessionExpirySeconds(60)
            .WithAutomaticReconnect()
            .WithKeepAliveSeconds(30)
            .OnConnected(context => Console.WriteLine("    [lifecycle] connected"))
            .OnDisconnected(context => Console.WriteLine("    [lifecycle] disconnected"))
            .OnReconnectFailed(context => Console.WriteLine("    [lifecycle] automatic reconnect finally gave up"))
            .Build();
        PlccomMqttConnectResult secondConnect = second.Connect();
        if (!secondConnect.IsGood)
        {
            throw new InvalidOperationException("CONNECT (resumed session) failed: "
                + secondConnect.Quality + " - " + secondConnect.Message);
        }
        try
        {
            PlccomMqttMessage queued = second.Receive(3000);
            if (queued == null)
            {
                throw new InvalidOperationException("No queued message was replayed after reconnect.");
            }
            Console.WriteLine("    received queued payload: '" + queued.GetPayloadText() + "'");
            Console.WriteLine();
            Console.WriteLine("  Success: the persistent session queued the message and replayed it.");
        }
        finally
        {
            second.Dispose();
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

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
using PLCcom.Mqtt.Broker;

namespace PLCcom.Mqtt.Examples.Broker.Basics;

/// <summary>
/// Workshop 12 - Listeners and Bind Addresses (Basics)
///
/// <para>WHAT THIS WORKSHOP SHOWS<br/>
/// Where and how a broker accepts clients. It explains the bind address (which
/// network interface accepts connections) and shows that one broker can expose
/// several listeners at once - here two TCP ports and a WebSocket listener - all
/// sharing the same broker state (sessions, subscriptions, retained messages).</para>
///
/// <para>WHEN YOU NEED THIS IN REAL APPLICATIONS<br/>
/// Deployment and firewall control: bind only to loopback for local tests, bind
/// to a specific interface in production, offer a plain TCP port for native
/// clients and a WebSocket port for browser or proxy clients at the same time.</para>
///
/// <para>MATCHING CLIENT<br/>
/// Connect any MQTT client (Client Workshop 11, or a browser MQTT client for the
/// WebSocket port) to one of the printed endpoints.</para>
///
/// <para>MQTT TERMS USED HERE<br/>
/// - Bind address      : the local interface the listener binds to. 127.0.0.1 is
///                       loopback (local only); 0.0.0.0 accepts from any
///                       interface (use with a firewall and authentication).<br/>
/// - Multiple listeners: several entry points on ONE broker instance, described
///                       with PlccomMqttBrokerListenerOptions and a name each.<br/>
/// - WebSocket listener: MQTT tunneled over WebSocket, useful for browsers and
///                       HTTP-friendly infrastructure.</para>
///
/// <para>EXPECTED RESULT<br/>
/// One broker reports several listener endpoints (two TCP ports and one
/// WebSocket port), each with its configured name.</para>
/// </summary>
public static class _12_ListenersAndBindings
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

    // Loopback keeps the workshop local. Change to a real interface address (or
    // 0.0.0.0) once authentication is configured for a networked deployment.
    private const string BindAddress = "127.0.0.1";

    // Listener ports. 1883 is the standard MQTT port; the second TCP and the
    // WebSocket use neighbouring ports. If one is already in use by another broker
    // (for example Mosquitto on 1883), change it here or stop the other broker.
    private const int Tcp1Port = 1883; // first plain TCP listener (standard MQTT port)
    private const int Tcp2Port = 1884; // second plain TCP listener
    private const int WsPort   = 8080; // WebSocket listener

    /// <summary>Opens the console and runs the workshop.</summary>
    public static void Main()
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        Console.WriteLine("PLCcom MQTT Broker Workshop 12 - Listeners and Bind Addresses");
        Console.WriteLine();
        try
        {
            Start();
        }
        catch (Exception ex)
        {
            Console.WriteLine();
            Console.WriteLine("  The broker could not be started.");
            Console.WriteLine("  One of the configured ports may already be in use.");
            Console.WriteLine("  Technical detail: " + ex.Message);
        }
        finally
        {
            Console.WriteLine();
            Console.Write("  Press ENTER to exit...");
            Console.ReadLine();
        }
    }

    /// <summary>Starts one broker with several listeners and prints all bound ports.</summary>
    public static void Start()
    {
        Console.WriteLine("╔════════════════════════════════════════════════════════════════════════════╗");
        Console.WriteLine("║  What this workshop demonstrates                                           ║");
        Console.WriteLine("║                                                                            ║");
        Console.WriteLine("║  Listeners and bind addresses: where and how the broker accepts clients.   ║");
        Console.WriteLine("║                                                                            ║");
        Console.WriteLine("║  Each PlccomMqttBrokerListenerOptions entry names one entry point and      ║");
        Console.WriteLine("║  chooses its port and network interface. 127.0.0.1 is loopback (local      ║");
        Console.WriteLine("║  only); 0.0.0.0 would accept from anywhere. Several listeners (e.g. two    ║");
        Console.WriteLine("║  TCP ports plus WebSocket) can run on ONE broker - they all share the      ║");
        Console.WriteLine("║  same broker state.                                                        ║");
        Console.WriteLine("║                                                                            ║");
        Console.WriteLine("║  Pair with any MQTT client on the printed ports.                           ║");
        Console.WriteLine("║                                                                            ║");
        Console.WriteLine("║  Expected result: one broker reports several listener endpoints.           ║");
        Console.WriteLine("╚════════════════════════════════════════════════════════════════════════════╝");
        Console.WriteLine();

        // -- Step 1: configure several listeners on one broker ----------------
        // WithListeners(...) describes every entry point in one visible list.
        // Each listener has a name (so it can be found again in BoundListeners),
        // a bind address and a port. All of them belong to the SAME broker, so a
        // message published on one listener is visible to subscribers on another.
        Console.WriteLine("  Starting one broker with two TCP listeners and one WebSocket listener ...");
        PlccomMqttBroker broker = new PlccomMqttBrokerBuilder().WithLicense(LicenseUser, LicenseSerial)
            .WithListeners(new[]
            {
                PlccomMqttBrokerListenerOptions.Tcp("tcp-1", BindAddress, Tcp1Port),   // first TCP entry point
                PlccomMqttBrokerListenerOptions.Tcp("tcp-2", BindAddress, Tcp2Port),   // second TCP entry point
                PlccomMqttBrokerListenerOptions.WebSocket("ws", BindAddress, WsPort)   // WebSocket entry point
            })
            .Start();

        try
        {
            // -- Step 2: report every bound endpoint --------------------------
            // BoundListeners reports each listener with its name and bound port.
            Console.WriteLine("  Broker is running with these endpoints:");
            foreach (PlccomMqttBrokerBoundListener listener in broker.BoundListeners)
            {
                string scheme = listener.Name == "ws" ? "ws" : "mqtt";
                string suffix = listener.Name == "ws" ? "/mqtt" : string.Empty;
                Console.WriteLine("    " + listener.Name.PadRight(6) + " : "
                    + scheme + "://" + BindAddress + ":" + listener.Port + suffix);
            }
            Console.WriteLine();
            Console.WriteLine("  Success: one broker is serving three listeners over shared broker state.");
        }
        finally
        {
            broker.Stop();
            Console.WriteLine("  Broker stopped.");
        }
    }
}

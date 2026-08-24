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
/// Workshop 11 - First Broker (Basics)
///
/// <para>WHAT THIS WORKSHOP SHOWS<br/>
/// The smallest standalone MQTT broker: build it, start a plain TCP listener,
/// read the bound port, keep it running and stop it cleanly. This is the broker
/// counterpart to Client Workshop 11 and the right file to read first on the
/// broker side.</para>
///
/// <para>WHEN YOU NEED THIS IN REAL APPLICATIONS<br/>
/// Whenever an application should host its own MQTT broker - for a self-contained
/// product, an edge gateway or a test environment - instead of depending on an
/// external broker installation.</para>
///
/// <para>MATCHING CLIENT<br/>
/// Pair this with Client Workshop 11 (First Connection), or connect any MQTT
/// client (for example mosquitto_sub / MQTT Explorer) to the printed address.</para>
///
/// <para>MQTT TERMS USED HERE<br/>
/// - Broker         : the server that accepts MQTT connections and routes
///                    messages between publishers and subscribers.<br/>
/// - TCP listener   : the network entry point clients connect to.<br/>
/// - Bound port     : the local port the listener is using. This workshop uses
///                    1883, the standard MQTT port and the default in Client
///                    Workshop 11.<br/>
/// - Default policy : with no access validator configured, the broker allows
///                    anonymous clients and all topic operations.</para>
///
/// <para>EXPECTED RESULT<br/>
/// The broker starts and prints the TCP address it is listening on, then stops
/// cleanly when you press ENTER.</para>
/// </summary>
public static class _11_FirstBroker
{
    // === YOUR PLCCOM LICENSE =================================================
    // Important !!!!!!!!!!!!!!!!!!
    // Enter your Username + Serial here! Please note: with blank fields the library runs
    // for 15 minutes during a debug session. Both values can also come
    // from configuration or an environment variable.
    // A broker (or broker+client) license is required for the broker workshops.
    // Free trial license (14 days, uninterrupted): https://www.indi-an.com/en/plccom/mqtt/mqtt-download/
    private const string LicenseUser   = "";
    private const string LicenseSerial = "";
    // =========================================================================

    // The bind address and port for the TCP listener. 127.0.0.1 keeps the broker
    // local to this machine; 1883 is the standard MQTT port and the default of
    // Client Workshop 11, so "start broker 11, run client 11" just works. If
    // another broker (for example Mosquitto) already uses 1883, stop it first.
    private const string BindAddress = "127.0.0.1";
    private const int    TcpPort     = 1883;

    /// <summary>Opens the console and runs the workshop.</summary>
    public static void Main()
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        Console.WriteLine("PLCcom MQTT Broker Workshop 11 - First Broker");
        Console.WriteLine();
        try
        {
            Start();
        }
        catch (Exception ex)
        {
            Console.WriteLine();
            Console.WriteLine("  The broker could not be started.");
            Console.WriteLine("  Port " + TcpPort + " may already be in use (another broker or a previous run).");
            Console.WriteLine("  Technical detail: " + ex.Message);
        }
        finally
        {
            Console.WriteLine();
            Console.Write("  Press ENTER to exit...");
            Console.ReadLine();
        }
    }

    /// <summary>Starts a minimal standalone broker and prints its bound address.</summary>
    public static void Start()
    {
        Console.WriteLine("╔════════════════════════════════════════════════════════════════════════════╗");
        Console.WriteLine("║  What this workshop demonstrates                                           ║");
        Console.WriteLine("║                                                                            ║");
        Console.WriteLine("║  The smallest standalone MQTT broker: start it, read the bound port,       ║");
        Console.WriteLine("║  keep it running and stop it cleanly.                                      ║");
        Console.WriteLine("║                                                                            ║");
        Console.WriteLine("║  With no access validator configured, the broker uses its default open     ║");
        Console.WriteLine("║  policy (anonymous clients allowed) - convenient for local tests.          ║");
        Console.WriteLine("║                                                                            ║");
        Console.WriteLine("║  Pair with Client Workshop 11 (First Connection), or connect any MQTT      ║");
        Console.WriteLine("║  client to the printed address.                                            ║");
        Console.WriteLine("║                                                                            ║");
        Console.WriteLine("║  Expected result: the broker reports the TCP port it is listening on.      ║");
        Console.WriteLine("╚════════════════════════════════════════════════════════════════════════════╝");
        Console.WriteLine();

        // -- Step 1: build and start the broker -------------------------------
        // The builder creates the broker. WithTcpListener(...) adds one plain TCP entry point; Start()
        // binds it and returns the running broker. No access validator is
        // configured, so the broker uses its default open policy.
        Console.WriteLine("  Starting the broker ...");
        PlccomMqttBroker broker = new PlccomMqttBrokerBuilder().WithLicense(LicenseUser, LicenseSerial)
            .WithTcpListener(BindAddress, TcpPort)
            .Start();

        try
        {
            // -- Step 2: report the bound endpoint ----------------------------
            // BoundListeners reports the actually bound port.
            int port = broker.BoundListeners[0].Port;
            Console.WriteLine("  Broker is running.");
            Console.WriteLine("  Listening on : mqtt://" + BindAddress + ":" + port);
            Console.WriteLine();
            Console.WriteLine("  Connect Client Workshop 11 (or any MQTT client) to that address.");
            Console.WriteLine("  Success: the standalone broker started and is accepting connections.");
        }
        finally
        {
            // -- Step 3: stop the broker cleanly ------------------------------
            // Stop() stops the listeners and releases the broker's resources.
            broker.Stop();
            Console.WriteLine("  Broker stopped.");
        }
    }
}

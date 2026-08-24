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
using System.Net;
using System.Security.Cryptography.X509Certificates;
using PLCcom.Mqtt.Broker;
using PLCcom.Mqtt.Pki;

namespace PLCcom.Mqtt.Examples.Broker.Basics;

/// <summary>
/// Workshop 14 - All Listener Types with Per-Port Certificates (Basics)
///
/// <para>WHAT THIS WORKSHOP SHOWS<br/>
/// One broker serving all four MQTT transports at the same time - plain TCP,
/// WebSocket (ws), TLS (mqtts) and secure WebSocket (wss) - all sharing the same
/// broker state. It also shows per-port TLS certificates: every TLS/WSS listener
/// carries its own TLS options, so the TLS port below presents a different
/// certificate than the WSS port.</para>
///
/// <para>WHEN YOU NEED THIS IN REAL APPLICATIONS<br/>
/// A single broker often has to serve native MQTT clients, browser clients over
/// WebSocket, and encrypted variants of both. Per-port certificates let one
/// broker present different server identities on different ports (for example a
/// public certificate on one port and an internal one on another).</para>
///
/// <para>MATCHING CLIENT<br/>
/// Client Workshop 11 connects over plain TCP or WS; Client Workshop 41 connects
/// over TLS (mqtts) and secure WebSocket (wss). This workshop stays broker-only.</para>
///
/// <para>MQTT TERMS USED HERE<br/>
/// - Combined listeners   : several transports (TCP/WS/TLS/WSS) on one broker.<br/>
/// - Per-port certificate : each TLS/WSS listener receives its own
///                          PlccomMqttBrokerTlsOptions and with it its own server
///                          certificate. The broker uses an explicit certificate
///                          as-is; make sure its SAN list matches the endpoint
///                          host clients will use.</para>
///
/// <para>EXPECTED RESULT<br/>
/// The broker reports its TCP, WS, TLS and WSS ports; the TLS port uses its own
/// per-port certificate and the WSS port uses the other one.</para>
/// </summary>
public static class _14_AllListenerTypes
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

    private const string BindAddress = "127.0.0.1";

    // Standard MQTT-style ports for the four listeners. Change them to fit your
    // deployment; if one is already in use by another broker (for example Mosquitto
    // on 1883 / 8883), change it here or stop the other broker.
    private const int TcpPort = 1883; // plain TCP  (mqtt)
    private const int WsPort  = 8080; // plain WebSocket (ws)
    private const int TlsPort = 8883; // TLS        (mqtts) - own certificate
    private const int WssPort = 8443; // secure WebSocket (wss) - other certificate

    // Auto-created certificates in the local PKI folder.
    private const string PkiFolder     = "./pki";
    private const string DefaultAlias  = "workshop-broker-default";
    private const string SpecialAlias  = "workshop-broker-tlsport";
    private const string CertPassword  = "changeit";
    private const int    CertValidDays = 365;

    /// <summary>Opens the console and runs the workshop.</summary>
    public static void Main()
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        Console.WriteLine("PLCcom MQTT Broker Workshop 14 - All Listener Types");
        Console.WriteLine();
        try
        {
            Start();
        }
        catch (Exception ex)
        {
            Console.WriteLine();
            Console.WriteLine("  The multi-listener broker could not be started.");
            Console.WriteLine("  A configured port may already be in use. Technical detail: " + ex.Message);
        }
        finally
        {
            Console.WriteLine();
            Console.Write("  Press ENTER to exit...");
            Console.ReadLine();
        }
    }

    /// <summary>
    /// Starts one broker with TCP, WS, TLS and WSS listeners and a per-port
    /// certificate on the TLS port.
    /// </summary>
    public static void Start()
    {
        Console.WriteLine("╔════════════════════════════════════════════════════════════════════════════╗");
        Console.WriteLine("║  What this workshop demonstrates                                           ║");
        Console.WriteLine("║                                                                            ║");
        Console.WriteLine("║  One broker serving all four transports at once: plain TCP, WebSocket (ws),║");
        Console.WriteLine("║  TLS (mqtts) and secure WebSocket (wss) - sharing the same broker state.   ║");
        Console.WriteLine("║                                                                            ║");
        Console.WriteLine("║  Per-port certificates: every TLS/WSS listener carries its OWN TLS options ║");
        Console.WriteLine("║  and with them its own certificate. Here the TLS port presents a different ║");
        Console.WriteLine("║  certificate than the WSS port - that is how one broker can present        ║");
        Console.WriteLine("║  different identities on different ports.                                  ║");
        Console.WriteLine("║                                                                            ║");
        Console.WriteLine("║  Certificates are auto-created in ./pki (production uses company PKI).     ║");
        Console.WriteLine("║                                                                            ║");
        Console.WriteLine("║  Expected result: TCP, WS, TLS and WSS ports are reported; the TLS port    ║");
        Console.WriteLine("║  uses its own per-port certificate, the WSS port the other one.            ║");
        Console.WriteLine("╚════════════════════════════════════════════════════════════════════════════╝");
        Console.WriteLine();

        // -- Step 1: obtain two server certificates ---------------------------
        // A "default" certificate for the WSS listener, and a separate certificate
        // for the TLS port. Both are loaded from the PKI store, or created there
        // on first run - each with BindAddress in the SAN list so strict clients
        // can verify both trust and endpoint identity.
        Console.WriteLine("  Preparing certificates in " + PkiFolder + " ...");
        PlccomMqttPkiStore pkiStore = new PlccomMqttPkiStore(PkiFolder);
        X509Certificate2 defaultCertificate = new PlccomMqttOwnCertificate(
            pkiStore, DefaultAlias, CertPassword, CertValidDays,
            "CN=plccom-workshop-broker-default",
            new[] { "localhost" },
            new[] { IPAddress.Parse(BindAddress) }).LoadOrCreate();
        X509Certificate2 perPortCertificate = new PlccomMqttOwnCertificate(
            pkiStore, SpecialAlias, CertPassword, CertValidDays,
            "CN=plccom-workshop-broker-tlsport",
            new[] { "localhost" },
            new[] { IPAddress.Parse(BindAddress) }).LoadOrCreate();

        // Each secure listener gets its own TLS options - and with them its own
        // certificate. This is the per-port certificate mechanism.
        PlccomMqttBrokerTlsOptions tlsPortOptions =
            PlccomMqttBrokerTlsOptions.CreateBuilder(perPortCertificate).Build();
        PlccomMqttBrokerTlsOptions wssPortOptions =
            PlccomMqttBrokerTlsOptions.CreateBuilder(defaultCertificate).Build();

        // -- Step 2: start all four listeners on one broker -------------------
        Console.WriteLine("  Starting TCP, WS, TLS and WSS listeners on one broker ...");
        PlccomMqttBroker broker = new PlccomMqttBrokerBuilder().WithLicense(LicenseUser, LicenseSerial)
            .WithListeners(new[]
            {
                PlccomMqttBrokerListenerOptions.Tcp("tcp", BindAddress, TcpPort),                       // plain TCP
                PlccomMqttBrokerListenerOptions.WebSocket("ws", BindAddress, WsPort),                   // plain WebSocket
                PlccomMqttBrokerListenerOptions.Tls("tls", BindAddress, TlsPort, tlsPortOptions),       // mqtts (own certificate)
                PlccomMqttBrokerListenerOptions.SecureWebSocket("wss", BindAddress, WssPort, wssPortOptions) // wss (other certificate)
            })
            .Start();

        try
        {
            // -- Step 3: report the endpoints ---------------------------------
            Console.WriteLine("  Broker is running with all four listener types:");
            Console.WriteLine("    plain TCP        : mqtt://" + BindAddress + ":" + TcpPort);
            Console.WriteLine("    plain WebSocket  : ws://" + BindAddress + ":" + WsPort + "/mqtt");
            Console.WriteLine("    TLS              : mqtts://" + BindAddress + ":" + TlsPort
                + "   (per-port certificate '" + SpecialAlias + "')");
            Console.WriteLine("    secure WebSocket : wss://" + BindAddress + ":" + WssPort + "/mqtt"
                + "  (certificate '" + DefaultAlias + "')");
            Console.WriteLine();
            Console.WriteLine("  Success: one broker serves TCP/WS/TLS/WSS, and the TLS port presents its");
            Console.WriteLine("  own per-port certificate while the WSS port uses the other one.");
        }
        finally
        {
            broker.Stop();
            Console.WriteLine("  Broker stopped.");
        }
    }
}

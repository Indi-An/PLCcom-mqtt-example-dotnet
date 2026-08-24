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
/// Workshop 13 - Secure Listeners: TLS and WSS (Basics)
///
/// <para>WHAT THIS WORKSHOP SHOWS<br/>
/// How to run encrypted listeners on the broker: a TLS listener (mqtts) and a
/// secure WebSocket listener (wss), next to a plain TCP listener for migration.
/// It also shows where the broker's server certificate comes from - here
/// auto-created in a local PKI folder so the workshop runs without external
/// files.</para>
///
/// <para>WHEN YOU NEED THIS IN REAL APPLICATIONS<br/>
/// Any broker reachable outside a fully trusted network. TLS protects the
/// transport and gives the broker a verifiable server identity before MQTT
/// authentication even begins.</para>
///
/// <para>MATCHING CLIENT<br/>
/// Pair this with Client Workshop 41 (Secure Connection). The client needs to
/// trust this broker's certificate (export it from the ./pki folder for the
/// client's PKI options).</para>
///
/// <para>MQTT TERMS USED HERE<br/>
/// - TLS listener (mqtts)  : encrypted MQTT over TCP.<br/>
/// - Secure WebSocket (wss): encrypted MQTT over WebSocket.<br/>
/// - Server certificate    : the broker's TLS identity. Production uses the
///                           company PKI; this workshop auto-creates a self-signed
///                           certificate in ./pki via PlccomMqttOwnCertificate.
///                           The certificate must contain the listener host as
///                           DNS/IP SAN; otherwise strict clients reject it.<br/>
/// - Per-listener certificate : every TLS/WSS listener carries its own
///                           PlccomMqttBrokerTlsOptions, so each port can present
///                           its own certificate (see Broker Workshop 14).</para>
///
/// <para>EXPECTED RESULT<br/>
/// The broker starts a plain TCP, a TLS and a secure WebSocket listener and
/// prints all three bound ports.</para>
/// </summary>
public static class _13_SecureListeners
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

    // Standard MQTT ports: 1883 plain, 8883 TLS. The TLS port 8883 matches the
    // default of Client Workshop 41. If one is already in use by another broker
    // (for example Mosquitto), change it here or stop the other broker.
    private const int PlainPort = 1883; // plain TCP (mqtt)  - for migration
    private const int TlsPort   = 8883; // TLS (mqtts)       - matches Client Workshop 41
    private const int WssPort   = 8443; // secure WebSocket (wss)

    // Where the auto-created server certificate is stored. On the first run the
    // certificate and key are generated here; later runs reuse them.
    private const string PkiFolder     = "./pki";
    private const string CertAlias     = "workshop-broker";
    private const string CertPassword  = "changeit";
    private const int    CertValidDays = 365;

    /// <summary>Opens the console and runs the workshop.</summary>
    public static void Main()
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        Console.WriteLine("PLCcom MQTT Broker Workshop 13 - Secure Listeners (TLS / WSS)");
        Console.WriteLine();
        try
        {
            Start();
        }
        catch (Exception ex)
        {
            Console.WriteLine();
            Console.WriteLine("  The secure broker could not be started.");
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

    /// <summary>Starts a broker with plain TCP, TLS and secure WebSocket listeners.</summary>
    public static void Start()
    {
        Console.WriteLine("╔════════════════════════════════════════════════════════════════════════════╗");
        Console.WriteLine("║  What this workshop demonstrates                                           ║");
        Console.WriteLine("║                                                                            ║");
        Console.WriteLine("║  Secure listeners: TLS (mqtts) and secure WebSocket (wss) on one broker,   ║");
        Console.WriteLine("║  next to a plain TCP listener for migration.                               ║");
        Console.WriteLine("║                                                                            ║");
        Console.WriteLine("║  The broker needs a server certificate. This workshop auto-creates a       ║");
        Console.WriteLine("║  self-signed one in a local ./pki folder (production uses company PKI).    ║");
        Console.WriteLine("║  Every TLS/WSS listener carries its own TLS options, so each port can      ║");
        Console.WriteLine("║  present its own certificate (see Broker Workshop 14).                     ║");
        Console.WriteLine("║                                                                            ║");
        Console.WriteLine("║  Pair with Client Workshop 41 (Secure Connection).                         ║");
        Console.WriteLine("║                                                                            ║");
        Console.WriteLine("║  Expected result: the broker reports plain, TLS and WSS listener ports.    ║");
        Console.WriteLine("╚════════════════════════════════════════════════════════════════════════════╝");
        Console.WriteLine();

        // -- Step 1: obtain a server certificate ------------------------------
        // PlccomMqttOwnCertificate loads an existing identity from the PKI store,
        // or creates a self-signed one there if none exists yet. This is the
        // visible source of the broker's TLS identity; a production broker would
        // instead load company-issued material. The certificate is created with
        // BindAddress in its SAN list so strict clients can verify the endpoint.
        Console.WriteLine("  Preparing the broker server certificate in " + PkiFolder + " ...");
        PlccomMqttPkiStore pkiStore = new PlccomMqttPkiStore(PkiFolder);
        PlccomMqttOwnCertificate ownCertificate = new PlccomMqttOwnCertificate(
            pkiStore,
            CertAlias,
            CertPassword,
            CertValidDays,
            "CN=plccom-workshop-broker",
            new[] { "localhost" },
            new[] { IPAddress.Parse(BindAddress) });
        X509Certificate2 serverCertificate = ownCertificate.LoadOrCreate();

        // The TLS options carry the server identity for one listener. Both secure
        // listeners below reuse the same options here; Workshop 14 gives each
        // port its own certificate instead.
        PlccomMqttBrokerTlsOptions tlsOptions = PlccomMqttBrokerTlsOptions.CreateBuilder(serverCertificate)
            .Build();

        // -- Step 2: start plain, TLS and secure WebSocket listeners ----------
        // Each entry in WithListeners(...) is one named entry point; the TLS and
        // WSS listeners receive the TLS options (and with them the certificate).
        Console.WriteLine("  Starting plain TCP, TLS and secure WebSocket listeners ...");
        PlccomMqttBroker broker = new PlccomMqttBrokerBuilder().WithLicense(LicenseUser, LicenseSerial)
            .WithListeners(new[]
            {
                PlccomMqttBrokerListenerOptions.Tcp("plain", BindAddress, PlainPort),                  // mqtt:// (migration)
                PlccomMqttBrokerListenerOptions.Tls("tls", BindAddress, TlsPort, tlsOptions),          // mqtts://
                PlccomMqttBrokerListenerOptions.SecureWebSocket("wss", BindAddress, WssPort, tlsOptions) // wss://
            })
            .Start();

        try
        {
            // -- Step 3: report the bound endpoints ---------------------------
            Console.WriteLine("  Broker is running with these endpoints:");
            foreach (PlccomMqttBrokerBoundListener listener in broker.BoundListeners)
            {
                switch (listener.Name)
                {
                    case "plain":
                        Console.WriteLine("    plain TCP        : mqtt://" + BindAddress + ":" + listener.Port);
                        break;
                    case "tls":
                        Console.WriteLine("    TLS              : mqtts://" + BindAddress + ":" + listener.Port);
                        break;
                    case "wss":
                        Console.WriteLine("    secure WebSocket : wss://" + BindAddress + ":" + listener.Port + "/mqtt");
                        break;
                }
            }
            Console.WriteLine();
            Console.WriteLine("  A client must trust this broker's certificate (see " + PkiFolder + "). Client");
            Console.WriteLine("  Workshop 41 shows the client-side trust configuration.");
            Console.WriteLine("  Success: encrypted listeners are ready alongside the plain TCP port.");
        }
        finally
        {
            broker.Stop();
            Console.WriteLine("  Broker stopped.");
        }
    }
}

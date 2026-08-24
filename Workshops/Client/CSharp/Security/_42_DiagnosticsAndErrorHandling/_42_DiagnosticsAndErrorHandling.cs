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
using System.Threading;
using PLCcom.Mqtt.Client;
using PLCcom.Mqtt.Diagnostics;

namespace PLCcom.Mqtt.Examples.Client.Security;

/// <summary>
/// Workshop 42 - Diagnostics and Error Handling (Security &amp; Operations)
///
/// <para>WHAT THIS WORKSHOP SHOWS<br/>
/// How to observe what the client is doing and how to handle failures cleanly,
/// without tying the SDK to a specific logging framework. It covers three
/// things: a diagnostic listener that receives structured events, the
/// WithDiagnosticLevel(...) filter that controls how much is delivered, and the
/// OperationResult/Quality that every high-level call returns.</para>
///
/// <para>WHEN YOU NEED THIS IN REAL APPLICATIONS<br/>
/// Production operation and support: forward diagnostics into your own logging
/// or monitoring, react to recoverable problems (a failing message handler, a
/// dropped connection) and turn library results into clear application errors.</para>
///
/// <para>BROKER FOR THIS WORKSHOP<br/>
/// This client workshop needs a running MQTT broker. Start Broker Workshop 11
/// (First Broker) first, or point BrokerEndpoint below at any MQTT broker of
/// your choice (for example a local Mosquitto). No broker is embedded here, so
/// a client-only PLCcom license is enough. Override with
/// PLCCOM_MQTT_WORKSHOP_ENDPOINT=mqtt://host:port .</para>
///
/// <para>MQTT TERMS USED HERE<br/>
/// - Diagnostic event   : a structured SDK-to-application signal with severity,
///                        category, code and message. It never contains
///                        passwords or payload bytes.<br/>
/// - Diagnostic level   : Off, Fatal, Error, Warning, Info or Debug - the
///                        minimum severity delivered to the listener.<br/>
/// - OperationResult    : the return value of connect/subscribe/publish, whose
///                        Quality tells you whether the operation was Good.</para>
///
/// <para>EXPECTED RESULT<br/>
/// A deliberately failing message handler is reported as a diagnostic event
/// (the connection keeps working), operation Quality is printed, and a
/// deliberate misuse is caught as an exception.</para>
/// </summary>
public static class _42_DiagnosticsAndErrorHandling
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
    // Start Broker Workshop 11, or change this to any MQTT broker you like.
    // The scheme must be mqtt:// / mqtts:// / ws:// / wss:// - not tcp:// .
    private const string BrokerEndpoint = "mqtt://localhost:1883";
    // =========================================================================

    private const string Topic = "plccom/workshop/42/diagnostics";

    /// <summary>Opens the console and runs the workshop.</summary>
    public static void Main()
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        Console.WriteLine("PLCcom MQTT Workshop 42 - Diagnostics and Error Handling");
        Console.WriteLine();
        try
        {
            Start();
        }
        catch (Exception ex)
        {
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

    /// <summary>Demonstrates diagnostics, level filtering, quality checks and error handling.</summary>
    public static void Start()
    {
        Console.WriteLine("╔════════════════════════════════════════════════════════════════════════════╗");
        Console.WriteLine("║  What this workshop demonstrates                                           ║");
        Console.WriteLine("║                                                                            ║");
        Console.WriteLine("║  Diagnostics and error handling: see what the client is doing and react to ║");
        Console.WriteLine("║  problems without a fixed logging dependency.                              ║");
        Console.WriteLine("║                                                                            ║");
        Console.WriteLine("║  A diagnostic listener receives structured events (severity, category,     ║");
        Console.WriteLine("║  code, message). WithDiagnosticLevel(...) controls how much is delivered:  ║");
        Console.WriteLine("║  Off, Fatal, Error, Warning, Info or Debug.                                ║");
        Console.WriteLine("║                                                                            ║");
        Console.WriteLine("║  Every operation also returns an OperationResult with a Quality you can    ║");
        Console.WriteLine("║  check explicitly, and failures surface as exceptions you can catch.       ║");
        Console.WriteLine("║                                                                            ║");
        Console.WriteLine("║  Expected result: a deliberately failing message callback is reported as a ║");
        Console.WriteLine("║  diagnostic event, while the connection keeps working.                     ║");
        Console.WriteLine("╚════════════════════════════════════════════════════════════════════════════╝");
        Console.WriteLine();

        Console.WriteLine("  Broker endpoint : " + ResolveBrokerEndpoint());
        Console.WriteLine();

        // The diagnostic listener you implement (the extension point). An
        // application would forward the events into its logger or monitoring;
        // this workshop prints them and counts how many were delivered.
        ConsoleDiagnosticListener diagnostics = new ConsoleDiagnosticListener();

        // -- Step 1: build a client with the diagnostic listener and a level --
        // WithDiagnosticLevel(Warning) means Info/Debug events are filtered out
        // and only Warning and worse are delivered. Set it to Off to silence
        // diagnostics, or Debug while investigating a problem.
        PlccomMqttClient client = new PlccomMqttClientBuilder().WithLicense(LicenseUser, LicenseSerial)
            .WithIdentifier("plccom-workshop-42")
            .WithEndpoint(ResolveBrokerEndpoint())
            .UseMqtt5()
            .WithKeepAliveSeconds(30)
            .WithDiagnosticLevel(PlccomMqttDiagnosticLevel.Warning)
            .OnDiagnostic(diagnostics)
            .Build();

        try
        {
            // -- Step 2: connect and check the result Quality explicitly ------
            // Every high-level call returns an OperationResult. Rather than assume
            // success, we inspect the Quality. On failure, Message and
            // InnerException carry the details.
            PlccomMqttConnectResult connectResult = client.Connect();
            Console.WriteLine("  Connect quality : " + connectResult.Quality
                + " (IsGood=" + connectResult.IsGood + ")");
            if (!connectResult.IsGood)
            {
                throw new InvalidOperationException("CONNECT failed: " + connectResult.Message);
            }

            // -- Step 3: provoke a recoverable diagnostic ---------------------
            // We subscribe with a message handler that throws. When a message
            // arrives, the SDK catches the exception so it does NOT break the MQTT
            // connection, and instead reports it as a diagnostic event. This is a
            // realistic failure: a bug in application callback code.
            Console.WriteLine();
            Console.WriteLine("  Subscribing with a message handler that deliberately throws ...");
            client.CreateSubscribeBuilder(Topic)
                .WithQos1()
                .OnMessage(message =>
                {
                    throw new InvalidOperationException("simulated handler failure while processing a message");
                })
                .Send();

            Console.WriteLine("  Publishing a message to trigger the failing handler ...");
            client.CreatePublishBuilder(Topic, "trigger").WithQos1().WithPayloadFormatUtf8().Send();

            // Give the callback dispatcher a moment to run and report.
            Thread.Sleep(800);
            Console.WriteLine("  Diagnostic events delivered so far: " + diagnostics.Count
                + " (the connection is still usable)");

            // -- Step 4: turn a library failure into a clear application error -
            // Here we deliberately misuse the API to show error handling: we
            // dispose the client and then try to publish. The SDK reports the
            // problem through the result/exception model, which we catch and report.
            Console.WriteLine();
            Console.WriteLine("  Demonstrating error handling on a deliberate misuse (publish after dispose):");
            client.Dispose();
            try
            {
                PlccomMqttPublishResult afterDispose = client.CreatePublishBuilder(Topic, "too late").WithQos1().Send();
                // Depending on the implementation this either returns a bad-quality
                // result or throws; handle both paths clearly.
                if (!afterDispose.IsGood)
                {
                    Console.WriteLine("    handled as bad result : "
                        + afterDispose.Quality + " - " + afterDispose.Message);
                }
                else
                {
                    Console.WriteLine("    unexpectedly succeeded (implementation-dependent).");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("    handled as exception  : " + ex.GetType().Name
                    + " - " + ex.Message);
            }

            Console.WriteLine();
            Console.WriteLine("  Success: diagnostics were delivered and the failure was handled cleanly.");
        }
        finally
        {
            // Dispose() is safe to call again even if we already disposed above.
            client.Dispose();
        }
    }

    /// <summary>
    /// The diagnostic listener you implement. An application would forward each
    /// structured event (severity, category, code, message) to its logger,
    /// monitoring system or user interface; this workshop prints and counts them.
    /// </summary>
    private sealed class ConsoleDiagnosticListener : IPlccomMqttDiagnosticListener
    {
        private int count;

        public int Count => Volatile.Read(ref count);

        public void OnDiagnosticEvent(PlccomMqttDiagnosticEvent diagnosticEvent)
        {
            Interlocked.Increment(ref count);
            Console.WriteLine("    [diagnostic] " + diagnosticEvent.Severity
                + " " + diagnosticEvent.Category
                + " " + diagnosticEvent.Code
                + " : " + diagnosticEvent.Message);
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

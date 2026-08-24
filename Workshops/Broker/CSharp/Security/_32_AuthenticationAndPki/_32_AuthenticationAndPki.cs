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
using System.Linq;
using System.Net;
using System.Text;
using PLCcom.Mqtt.Broker;

namespace PLCcom.Mqtt.Examples.Broker.Security;

/// <summary>
/// Workshop 32 - Authentication and PKI (Security)
///
/// <para>WHAT THIS WORKSHOP SHOWS<br/>
/// The ways a client proves who it is to the broker, and where PKI fits in.
/// Username/password authentication is decided in the access validator's CONNECT
/// check. MQTT 5 Enhanced Authentication is an optional challenge-style method
/// your code owns. Certificate authentication (mTLS) is configured on the TLS
/// listener and validated against the TLS options - the transport side is shown
/// in Broker Workshop 13.</para>
///
/// <para>WHEN YOU NEED THIS IN REAL APPLICATIONS<br/>
/// Any broker that must know which client is connecting: simple deployments use
/// username/password, higher-assurance ones use client certificates (mTLS), and
/// custom identity systems use enhanced authentication tokens.</para>
///
/// <para>MATCHING CLIENT<br/>
/// Client Workshop 41 (Secure Connection) shows the client side of TLS and mTLS;
/// Client Workshop 43 (Enhanced Authentication) shows the client side of the
/// enhanced-authentication method installed here.</para>
///
/// <para>MQTT TERMS USED HERE<br/>
/// - Username/password      : credentials in CONNECT, checked by the validator.<br/>
/// - Enhanced Authentication: MQTT 5 AUTH exchange with an application method.<br/>
/// - Certificate / mTLS     : the TLS listener requires a client certificate.<br/>
/// - PKI store              : the folder structure the PKI helpers use to manage
///                            certificates (own identity, trusted, issuer).</para>
///
/// <para>EXPECTED RESULT<br/>
/// Valid credentials and a valid token are accepted; invalid ones are rejected
/// with a clear reason. No password or secret is ever printed.</para>
/// </summary>
public static class _32_AuthenticationAndPki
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

    private const string AuthMethod = "plccom.token";

    /// <summary>Opens the console and runs the workshop.</summary>
    public static void Main()
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        Console.WriteLine("PLCcom MQTT Broker Workshop 32 - Authentication and PKI");
        Console.WriteLine();
        try
        {
            Start();
        }
        catch (Exception ex)
        {
            Console.WriteLine();
            Console.WriteLine("  The authentication scenario failed.");
            Console.WriteLine("  Technical detail: " + ex.Message);
        }
        finally
        {
            Console.WriteLine();
            Console.Write("  Press ENTER to exit...");
            Console.ReadLine();
        }
    }

    /// <summary>Installs username/password and enhanced authentication and shows decisions.</summary>
    public static void Start()
    {
        Console.WriteLine("╔════════════════════════════════════════════════════════════════════════════╗");
        Console.WriteLine("║  What this workshop demonstrates                                           ║");
        Console.WriteLine("║                                                                            ║");
        Console.WriteLine("║  How clients authenticate to the broker, and where PKI fits in.            ║");
        Console.WriteLine("║                                                                            ║");
        Console.WriteLine("║  Username/password: checked in the access validator's CONNECT decision.    ║");
        Console.WriteLine("║  Enhanced Auth: an optional MQTT 5 challenge method your own code owns.    ║");
        Console.WriteLine("║  Certificate / mTLS: a TLS listener can require a client certificate,      ║");
        Console.WriteLine("║  validated through its TLS options - see Broker Workshop 13 for the TLS    ║");
        Console.WriteLine("║  server side.                                                              ║");
        Console.WriteLine("║                                                                            ║");
        Console.WriteLine("║  Passwords and secrets are never logged.                                   ║");
        Console.WriteLine("║                                                                            ║");
        Console.WriteLine("║  Expected result: valid credentials and token are accepted, invalid ones   ║");
        Console.WriteLine("║  are rejected with a clear reason.                                         ║");
        Console.WriteLine("╚════════════════════════════════════════════════════════════════════════════╝");
        Console.WriteLine();

        // -- Step 1: start the broker with both authentication hooks ----------
        // WithAccessValidator(...) handles username/password (and topic policy);
        // WithEnhancedAuthenticator(...) adds the optional MQTT 5 token method. A
        // real deployment would usually pick one primary method; both are shown
        // here so the API is visible in one place.
        WorkshopPasswordValidator passwords = new WorkshopPasswordValidator();
        WorkshopTokenAuthenticator tokens = new WorkshopTokenAuthenticator();
        PlccomMqttBroker broker = new PlccomMqttBrokerBuilder().WithLicense(LicenseUser, LicenseSerial)
            .WithTcpPort(1883) // standard MQTT port
            .WithAccessValidator(passwords)
            .WithEnhancedAuthenticator(tokens)
            .Start();
        try
        {
            Console.WriteLine("  Broker running on mqtt://127.0.0.1:" + broker.BoundListeners[0].Port);
            Console.WriteLine();

            // -- Step 2: username/password decisions --------------------------
            Console.WriteLine("  Username/password authentication:");
            PlccomMqttBrokerAccessDecision good = passwords.ValidateConnect(
                ConnectContext("panel-1", "operator", "secret"));
            Console.WriteLine("    operator/secret : allowed=" + good.Allowed
                + " principal=" + good.Principal);
            PlccomMqttBrokerAccessDecision bad = passwords.ValidateConnect(
                ConnectContext("panel-2", "operator", "wrong"));
            Console.WriteLine("    operator/wrong  : allowed=" + bad.Allowed
                + " reason=" + bad.DeniedReason);
            PlccomMqttBrokerAccessDecision unknown = passwords.ValidateConnect(
                ConnectContext("panel-3", "intruder", "x"));
            Console.WriteLine("    intruder/x      : allowed=" + unknown.Allowed
                + " reason=" + unknown.DeniedReason);

            // -- Step 3: enhanced authentication decisions --------------------
            Console.WriteLine();
            Console.WriteLine("  MQTT 5 enhanced authentication (method '" + AuthMethod + "'):");
            PlccomMqttBrokerEnhancedAuthResult tokenOk = tokens.OnConnect(
                AuthContext(AuthMethod, "token-123"));
            Console.WriteLine("    correct token   : success=" + tokenOk.IsSuccess);
            PlccomMqttBrokerEnhancedAuthResult tokenBad = tokens.OnConnect(
                AuthContext(AuthMethod, "nope"));
            Console.WriteLine("    wrong token     : success=" + tokenBad.IsSuccess
                + " reason=" + tokenBad.DeniedReason);
            PlccomMqttBrokerEnhancedAuthResult wrongMethod = tokens.OnConnect(
                AuthContext("some.other.method", "token-123"));
            Console.WriteLine("    wrong method    : badMethod=" + wrongMethod.IsBadAuthenticationMethod);

            // -- Step 4: certificate / mTLS note ------------------------------
            // Certificate authentication is configured on the TLS listener, not
            // here: the listener requests a client certificate and validates it
            // through its TLS options. See Broker Workshop 13 for starting TLS
            // listeners and providing the server certificate; the same TLS options
            // carry the client-certificate validation for mTLS.
            Console.WriteLine();
            Console.WriteLine("  Certificate / mTLS: configured on the TLS listener (see Broker Workshop 13).");
            Console.WriteLine();
            Console.WriteLine("  Success: username/password and enhanced authentication decisions are shown.");
        }
        finally
        {
            broker.Stop();
            Console.WriteLine("  Broker stopped.");
        }
    }

    private static PlccomMqttBrokerConnectContext ConnectContext(string clientId, string userName,
        string password)
    {
        byte[] passwordBytes = password == null ? null : Encoding.UTF8.GetBytes(password);
        return new PlccomMqttBrokerConnectContext(PlccomMqttBrokerProtocolVersion.Mqtt50,
            new IPEndPoint(IPAddress.Loopback, 1883), clientId, clientId, true, 30,
            userName, passwordBytes, passwordBytes != null, null, 0, false);
    }

    private static PlccomMqttBrokerEnhancedAuthContext AuthContext(string method, string data)
    {
        return new PlccomMqttBrokerEnhancedAuthContext(PlccomMqttBrokerProtocolVersion.Mqtt50,
            new IPEndPoint(IPAddress.Loopback, 1883), "auth-client", "auth-client",
            "operator", null, method, Encoding.UTF8.GetBytes(data), 0);
    }

    /// <summary>
    /// A tiny username/password policy. It authenticates known accounts and denies
    /// everything else. Passwords are compared and then cleared, never logged.
    /// </summary>
    private sealed class WorkshopPasswordValidator : IPlccomMqttBrokerAccessValidator
    {
        public PlccomMqttBrokerAccessDecision ValidateConnect(PlccomMqttBrokerConnectContext context)
        {
            byte[] password = context.Password;
            bool ok = context.UserName == "operator"
                && password != null
                && password.AsSpan().SequenceEqual(Encoding.UTF8.GetBytes("secret"));
            if (password != null)
            {
                Array.Clear(password, 0, password.Length);
            }
            if (ok)
            {
                return PlccomMqttBrokerAccessDecision.Allow("role=operator");
            }
            return PlccomMqttBrokerAccessDecision.Deny(
                PlccomMqttBrokerAccessDeniedReason.BadUserNameOrPassword,
                "Unknown user or wrong password.");
        }

        public PlccomMqttBrokerAccessDecision ValidatePublish(PlccomMqttBrokerPublishContext context)
        {
            return PlccomMqttBrokerAccessDecision.Allow(context.Principal);
        }

        public PlccomMqttBrokerAccessDecision ValidateSubscribe(PlccomMqttBrokerSubscriptionContext context)
        {
            return PlccomMqttBrokerAccessDecision.Allow(context.Principal);
        }

        public PlccomMqttBrokerAccessDecision ValidateUnsubscribe(PlccomMqttBrokerSubscriptionContext context)
        {
            return PlccomMqttBrokerAccessDecision.Allow(context.Principal);
        }
    }

    /// <summary>
    /// A tiny MQTT 5 enhanced authenticator that accepts one shared token. Real
    /// implementations would verify a signed token or call an identity service.
    /// </summary>
    private sealed class WorkshopTokenAuthenticator : IPlccomMqttBrokerEnhancedAuthenticator
    {
        private static readonly byte[] ExpectedToken = Encoding.UTF8.GetBytes("token-123");

        public PlccomMqttBrokerEnhancedAuthResult OnConnect(PlccomMqttBrokerEnhancedAuthContext context)
        {
            if (context.AuthenticationMethod != AuthMethod)
            {
                return PlccomMqttBrokerEnhancedAuthResult.BadAuthenticationMethod();
            }
            byte[] supplied = context.AuthenticationData;
            bool ok = supplied != null && supplied.AsSpan().SequenceEqual(ExpectedToken);
            if (supplied != null)
            {
                Array.Clear(supplied, 0, supplied.Length);
            }
            if (ok)
            {
                return PlccomMqttBrokerEnhancedAuthResult.Success();
            }
            return PlccomMqttBrokerEnhancedAuthResult.Deny(
                PlccomMqttBrokerAccessDeniedReason.BadUserNameOrPassword);
        }

        public PlccomMqttBrokerEnhancedAuthResult OnAuth(PlccomMqttBrokerEnhancedAuthContext context)
        {
            // Multi-step methods continue here; this single-step method reuses OnConnect.
            return OnConnect(context);
        }
    }
}

' MIT License
' Copyright (c) Indi.An GmbH
'
' Permission is hereby granted, free of charge, to any person obtaining a copy
' of this software and associated documentation files (the "Software"), to deal
' in the Software without restriction, including without limitation the rights
' to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
' copies of the Software, and to permit persons to whom the Software is
' furnished to do so, subject to the following conditions:
'
' The above copyright notice and this permission notice shall be included in all
' copies or substantial portions of the Software.
'
' THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
' IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
' FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
' AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
' LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
' OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
' SOFTWARE.

Imports System
Imports System.Security.Cryptography.X509Certificates
Imports PLCcom.Mqtt.Client
Imports PLCcom.Mqtt.Pki

''' <summary>
''' Workshop 41 - Secure Connection with TLS and mTLS (Security)
'''
''' <para>WHAT THIS WORKSHOP SHOWS<br/>
''' How to connect securely over TLS and what client-side PKI you configure. TLS
''' encrypts the transport; the client trusts the broker's certificate through
''' its PKI options. Mutual TLS (mTLS) additionally presents a client certificate
''' so the broker can verify this client too. The same options apply to secure
''' WebSockets (wss://).</para>
'''
''' <para>WHEN YOU NEED THIS IN REAL APPLICATIONS<br/>
''' Any connection that leaves a trusted network, and any deployment where the
''' broker must authenticate clients by certificate instead of (or in addition
''' to) username and password.</para>
'''
''' <para>BROKER FOR THIS WORKSHOP<br/>
''' This client workshop needs a running MQTT broker with a TLS listener. Start
''' Broker Workshop 13 (Secure Listeners) first, or point BrokerEndpoint below
''' at any TLS-enabled broker of your choice (for example a Mosquitto configured
''' with TLS). No broker is embedded here, so a client-only PLCcom license is
''' enough. You must also point BrokerCertificatePath at the broker's
''' certificate file so this client can trust it. Override the endpoint with
''' PLCCOM_MQTT_WORKSHOP_ENDPOINT=mqtts://host:8883 .</para>
'''
''' <para>MQTT TERMS USED HERE<br/>
''' - TLS (mqtts://)        : encrypts the transport and lets the client verify
'''                           the broker certificate.<br/>
''' - WSS (wss://)          : the same TLS, but over a WebSocket transport.<br/>
''' - Trusted certificate   : the broker certificate (or its CA) this client
'''                           accepts, configured in the PKI options.<br/>
''' - Client certificate / mTLS : this client's own certificate and private key,
'''                           presented so the broker can authenticate the client.<br/>
''' - Hostname/SAN check    : verifies that the broker certificate contains the
'''                           endpoint host as DNS or IP subject alternative name.
'''                           Trust alone is not enough: a trusted certificate
'''                           for a different host is still rejected.<br/>
''' - Custom validator      : instead of a trusted certificate you can plug in
'''                           your OWN remote-certificate validator (for example
'''                           certificate pinning). Toggle it with
'''                           UseCustomCertValidator below; when active PLCcom
'''                           skips its default validation and your code owns the
'''                           decision.</para>
'''
''' <para>EXPECTED RESULT<br/>
''' An encrypted connection is established and a message round-trips over TLS.</para>
''' </summary>
Public Module _41_SecureConnection

    ' === YOUR PLCCOM LICENSE =================================================
    ' Important !!!!!!!!!!!!!!!!!!
    ' Enter your Username + Serial here! Please note: with blank fields the library runs
    ' for 15 minutes during a debug session. Both values can also come
    ' from configuration or an environment variable.
    ' A client-only license is sufficient for the client workshops.
    ' Free trial license (14 days, uninterrupted): https://www.indi-an.com/en/plccom/mqtt/mqtt-download/
    Private Const LicenseUser As String = ""
    Private Const LicenseSerial As String = ""
    ' =========================================================================

    ' === BROKER TO CONNECT TO ================================================
    ' A TLS endpoint. Use mqtts:// for TLS over TCP or wss://host:443/mqtt for
    ' secure WebSockets. Start Broker Workshop 13 (Secure Listeners) or a TLS
    ' broker of your choice.
    Private Const BrokerEndpoint As String = "mqtts://localhost:8883"
    ' =========================================================================

    ' === TLS MATERIAL (client-side PKI) ======================================
    ' The broker certificate this client trusts. Point this at a certificate
    ' file (.cer/.crt/.pem) exported from the broker - for example the one the
    ' broker workshop wrote into its ./pki folder.
    Private Const BrokerCertificatePath As String = "./tls/broker-certificate.cer"

    ' Mutual TLS (optional): set to true and provide a PKCS#12 file with this
    ' client's certificate AND private key when the broker requires a client
    ' certificate.
    Private ReadOnly UseMutualTls As Boolean = False
    Private Const ClientPkcs12Path As String = "./tls/client-certificate.p12"
    Private Const ClientPkcs12Password As String = "changeit"

    ' Custom remote-certificate validator (optional): set to true to verify the
    ' broker certificate with your OWN code (for example certificate pinning)
    ' instead of the trusted certificate above. When active, your validator owns
    ' the entire trust decision.
    Private ReadOnly UseCustomCertValidator As Boolean = False

    ' Hostname verification is intentionally always enabled in this workshop.
    ' The broker certificate must contain the endpoint host in its SAN list.
    ' If you change BrokerEndpoint to another host name or IP address, create
    ' or trust a broker certificate that contains exactly that host.
    ' =========================================================================

    Private Const Topic As String = "plccom/workshop/41/secure"

    ''' <summary>Opens the console and runs the workshop.</summary>
    Public Sub Main()
        Console.OutputEncoding = System.Text.Encoding.UTF8
        Console.WriteLine("PLCcom MQTT Workshop 41 - Secure Connection (TLS / mTLS)")
        Console.WriteLine()
        Try
            Start()
        Catch ex As Exception
            Console.WriteLine()
            Console.WriteLine("  This workshop needs a TLS broker at " & ResolveBrokerEndpoint() &
                " and the broker certificate at " & BrokerCertificatePath & ".")
            Console.WriteLine("  Start Broker Workshop 13 (Secure Listeners) or a TLS broker, and make")
            Console.WriteLine("  sure the certificate file contains the broker certificate. Then run again.")
            Console.WriteLine("  Technical detail: " & ex.Message)
        Finally
            Console.WriteLine()
            Console.Write("  Press ENTER to exit...")
            Console.ReadLine()
        End Try
    End Sub

    ''' <summary>Builds client-side TLS options and performs a secure publish/subscribe.</summary>
    Public Sub Start()
        Console.WriteLine("╔════════════════════════════════════════════════════════════════════════════╗")
        Console.WriteLine("║  What this workshop demonstrates                                           ║")
        Console.WriteLine("║                                                                            ║")
        Console.WriteLine("║  How to connect securely over TLS, and the client-side PKI you configure.  ║")
        Console.WriteLine("║                                                                            ║")
        Console.WriteLine("║  TLS encrypts the transport (mqtts:// or wss://). You trust the broker     ║")
        Console.WriteLine("║  certificate through the PKI options so the client can verify the broker.  ║")
        Console.WriteLine("║                                                                            ║")
        Console.WriteLine("║  Mutual TLS (mTLS) adds a client certificate so the broker can also verify ║")
        Console.WriteLine("║  THIS client. Toggle UseMutualTls below.                                   ║")
        Console.WriteLine("║                                                                            ║")
        Console.WriteLine("║  Hostname verification checks the broker certificate matches the address.  ║")
        Console.WriteLine("║                                                                            ║")
        Console.WriteLine("║  Expected result: an encrypted connection is established and a message     ║")
        Console.WriteLine("║  round-trips over TLS.                                                     ║")
        Console.WriteLine("╚════════════════════════════════════════════════════════════════════════════╝")
        Console.WriteLine()

        Console.WriteLine("  Broker endpoint : " & ResolveBrokerEndpoint())
        Console.WriteLine()

        ' -- Step 1: build the client-side PKI / TLS options ------------------
        ' This is the actual lesson: which PKI material the client configures.
        ' The trusted certificate lets the client verify the broker; mTLS adds a
        ' client certificate so the broker can verify the client. None of this is
        ' hidden - it is the visible security configuration a real application owns.
        Dim tls As PlccomMqttTlsOptions.Builder = PlccomMqttTlsOptions.CreateBuilder().
            WithHostnameVerificationEnabled(True)

        If UseCustomCertValidator Then
            ' ALTERNATIVE to a trusted certificate: plug in your OWN certificate
            ' check via a remote-certificate validator delegate. When a validator
            ' is set, your code owns the ENTIRE trust decision - implement it
            ' carefully (pin a known fingerprint, call your security service, ...).
            Console.WriteLine("  Using a custom remote-certificate validator (no trusted certificate) ...")
            Dim pkiOptions As PlccomMqttPkiOptions = PlccomMqttPkiOptions.CreateBuilder().
                RemoteCertificateValidator(Function(context)
                                               ' The broker's certificate chain is context.RemoteCertificateChain.
                                               ' This demo only rejects an empty chain - NEVER accept blindly
                                               ' in production.
                                               If context.RemoteCertificateChain.Count = 0 Then
                                                   Return PlccomMqttRemoteCertificateValidationResult.Reject("no certificate presented")
                                               End If
                                               Return PlccomMqttRemoteCertificateValidationResult.Accept()
                                           End Function).
                Build()
            tls.WithPkiOptions(pkiOptions)
        Else
            ' DEFAULT: trust the broker certificate from a file. Loading the
            ' X509Certificate2 is written out here because owning the PKI material
            ' is part of the security lesson.
            Console.WriteLine("  Loading the trusted broker certificate from " & BrokerCertificatePath & " ...")
            Dim brokerCertificate As X509Certificate2 = X509CertificateLoader.LoadCertificateFromFile(BrokerCertificatePath)
            Dim pkiOptions As PlccomMqttPkiOptions = PlccomMqttPkiOptions.CreateBuilder().
                TrustedRemoteCertificate(brokerCertificate).   ' verify the broker
                Build()
            tls.WithPkiOptions(pkiOptions)
        End If

        If UseMutualTls Then
            ' For mutual TLS the client also loads its own certificate plus
            ' private key (a PKCS#12 file) and hands it to the TLS options.
            Console.WriteLine("  Loading the client certificate for mTLS from " & ClientPkcs12Path & " ...")
            Dim clientCertificate As X509Certificate2 =
                X509CertificateLoader.LoadPkcs12FromFile(ClientPkcs12Path, ClientPkcs12Password)
            tls.WithClientCertificate(clientCertificate)      ' let the broker verify us
        End If

        Dim tlsOptions As PlccomMqttTlsOptions = tls.Build()

        ' -- Step 2: build the client and enable TLS --------------------------
        ' UseTls(tlsOptions) turns the connection into an encrypted mqtts:// (or
        ' wss://) connection using exactly the options built above.
        Dim client As PlccomMqttClient = New PlccomMqttClientBuilder().WithLicense(LicenseUser, LicenseSerial).
            WithIdentifier("plccom-workshop-41").
            WithEndpoint(ResolveBrokerEndpoint()).
            UseMqtt5().
            UseTls(tlsOptions).
            WithKeepAliveSeconds(30).
            Build()

        Try
            ' -- Step 3: connect over TLS --------------------------------------
            Console.WriteLine("  Performing the TLS handshake and MQTT CONNECT ...")
            Dim connectResult As PlccomMqttConnectResult = client.Connect()
            If Not connectResult.IsGood Then
                Throw New InvalidOperationException("Secure CONNECT failed: " &
                    connectResult.Quality.ToString() & " - " & connectResult.Message)
            End If
            Console.WriteLine("  Connected securely. Negotiated protocol: " &
                connectResult.NegotiatedProtocolVersion.ToString())

            ' -- Step 4: a normal publish/subscribe, now encrypted -------------
            client.CreateSubscribeBuilder(Topic).WithQos1().Send()
            client.CreatePublishBuilder(Topic, "secret over TLS").WithQos1().WithPayloadFormatUtf8().Send()
            Dim received As PlccomMqttMessage = client.Receive(3000)
            If received Is Nothing Then
                Throw New InvalidOperationException("The message did not arrive over the secure connection.")
            End If
            Console.WriteLine("  Received over TLS: '" & received.GetPayloadText() & "'")
            Console.WriteLine()
            Console.WriteLine("  Success: the message round-tripped over an encrypted connection.")
        Finally
            client.Dispose()
        End Try
    End Sub

    ' Small private helper, kept inside this same workshop module on purpose: it
    ' only resolves the broker endpoint (constant, or an optional environment
    ' variable override for automation). It carries no MQTT learning logic.
    Private Function ResolveBrokerEndpoint() As String
        Return If(Environment.GetEnvironmentVariable("PLCCOM_MQTT_WORKSHOP_ENDPOINT"), BrokerEndpoint)
    End Function

End Module

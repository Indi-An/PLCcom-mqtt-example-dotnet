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
Imports System.Net
Imports System.Security.Cryptography.X509Certificates
Imports PLCcom.Mqtt.Broker
Imports PLCcom.Mqtt.Pki

''' <summary>
''' Workshop 14 - All Listener Types with Per-Port Certificates (Basics)
'''
''' <para>WHAT THIS WORKSHOP SHOWS<br/>
''' One broker serving all four MQTT transports at the same time - plain TCP,
''' WebSocket (ws), TLS (mqtts) and secure WebSocket (wss) - all sharing the same
''' broker state. It also shows per-port TLS certificates: every TLS/WSS listener
''' carries its own TLS options, so the TLS port below presents a different
''' certificate than the WSS port.</para>
'''
''' <para>WHEN YOU NEED THIS IN REAL APPLICATIONS<br/>
''' A single broker often has to serve native MQTT clients, browser clients over
''' WebSocket, and encrypted variants of both. Per-port certificates let one
''' broker present different server identities on different ports (for example a
''' public certificate on one port and an internal one on another).</para>
'''
''' <para>MATCHING CLIENT<br/>
''' Client Workshop 11 connects over plain TCP or WS; Client Workshop 41 connects
''' over TLS (mqtts) and secure WebSocket (wss). This workshop stays broker-only.</para>
'''
''' <para>MQTT TERMS USED HERE<br/>
''' - Combined listeners   : several transports (TCP/WS/TLS/WSS) on one broker.<br/>
''' - Per-port certificate : each TLS/WSS listener receives its own
'''                          PlccomMqttBrokerTlsOptions and with it its own server
'''                          certificate. The broker uses an explicit certificate
'''                          as-is; make sure its SAN list matches the endpoint
'''                          host clients will use.</para>
'''
''' <para>EXPECTED RESULT<br/>
''' The broker reports its TCP, WS, TLS and WSS ports; the TLS port uses its own
''' per-port certificate and the WSS port uses the other one.</para>
''' </summary>
Public Module _14_AllListenerTypes

    ' === YOUR PLCCOM LICENSE =================================================
    ' Important !!!!!!!!!!!!!!!!!!
    ' Enter your Username + Serial here! Please note: with blank fields the library runs
    ' for 15 minutes during a debug session. Both values can also come
    ' from configuration or an environment variable.
    ' A broker (or broker+client) license is required.
    ' Free trial license (14 days, uninterrupted): https://www.indi-an.com/en/plccom/mqtt/mqtt-download/
    Private Const LicenseUser As String = ""
    Private Const LicenseSerial As String = ""
    ' =========================================================================

    Private Const BindAddress As String = "127.0.0.1"

    ' Standard MQTT-style ports for the four listeners. Change them to fit your
    ' deployment; if one is already in use by another broker (for example Mosquitto
    ' on 1883 / 8883), change it here or stop the other broker.
    Private Const TcpPort As Integer = 1883 ' plain TCP  (mqtt)
    Private Const WsPort As Integer = 8080 ' plain WebSocket (ws)
    Private Const TlsPort As Integer = 8883 ' TLS        (mqtts) - own certificate
    Private Const WssPort As Integer = 8443 ' secure WebSocket (wss) - other certificate

    ' Auto-created certificates in the local PKI folder.
    Private Const PkiFolder As String = "./pki"
    Private Const DefaultAlias As String = "workshop-broker-default"
    Private Const SpecialAlias As String = "workshop-broker-tlsport"
    Private Const CertPassword As String = "changeit"
    Private Const CertValidDays As Integer = 365

    ''' <summary>Opens the console and runs the workshop.</summary>
    Public Sub Main()
        Console.OutputEncoding = System.Text.Encoding.UTF8
        Console.WriteLine("PLCcom MQTT Broker Workshop 14 - All Listener Types")
        Console.WriteLine()
        Try
            Start()
        Catch ex As Exception
            Console.WriteLine()
            Console.WriteLine("  The multi-listener broker could not be started.")
            Console.WriteLine("  A configured port may already be in use. Technical detail: " & ex.Message)
        Finally
            Console.WriteLine()
            Console.Write("  Press ENTER to exit...")
            Console.ReadLine()
        End Try
    End Sub

    ''' <summary>
    ''' Starts one broker with TCP, WS, TLS and WSS listeners and a per-port
    ''' certificate on the TLS port.
    ''' </summary>
    Public Sub Start()
        Console.WriteLine("╔════════════════════════════════════════════════════════════════════════════╗")
        Console.WriteLine("║  What this workshop demonstrates                                           ║")
        Console.WriteLine("║                                                                            ║")
        Console.WriteLine("║  One broker serving all four transports at once: plain TCP, WebSocket (ws),║")
        Console.WriteLine("║  TLS (mqtts) and secure WebSocket (wss) - sharing the same broker state.   ║")
        Console.WriteLine("║                                                                            ║")
        Console.WriteLine("║  Per-port certificates: every TLS/WSS listener carries its OWN TLS options ║")
        Console.WriteLine("║  and with them its own certificate. Here the TLS port presents a different ║")
        Console.WriteLine("║  certificate than the WSS port - that is how one broker can present        ║")
        Console.WriteLine("║  different identities on different ports.                                  ║")
        Console.WriteLine("║                                                                            ║")
        Console.WriteLine("║  Certificates are auto-created in ./pki (production uses company PKI).     ║")
        Console.WriteLine("║                                                                            ║")
        Console.WriteLine("║  Expected result: TCP, WS, TLS and WSS ports are reported; the TLS port    ║")
        Console.WriteLine("║  uses its own per-port certificate, the WSS port the other one.            ║")
        Console.WriteLine("╚════════════════════════════════════════════════════════════════════════════╝")
        Console.WriteLine()

        ' -- Step 1: obtain two server certificates ---------------------------
        ' A "default" certificate for the WSS listener, and a separate certificate
        ' for the TLS port. Both are loaded from the PKI store, or created there
        ' on first run - each with BindAddress in the SAN list so strict clients
        ' can verify both trust and endpoint identity.
        Console.WriteLine("  Preparing certificates in " & PkiFolder & " ...")
        Dim pkiStore As New PlccomMqttPkiStore(PkiFolder)
        Dim defaultCertificate As X509Certificate2 = New PlccomMqttOwnCertificate(
            pkiStore, DefaultAlias, CertPassword, CertValidDays,
            "CN=plccom-workshop-broker-default",
            New String() {"localhost"},
            New IPAddress() {IPAddress.Parse(BindAddress)}).LoadOrCreate()
        Dim perPortCertificate As X509Certificate2 = New PlccomMqttOwnCertificate(
            pkiStore, SpecialAlias, CertPassword, CertValidDays,
            "CN=plccom-workshop-broker-tlsport",
            New String() {"localhost"},
            New IPAddress() {IPAddress.Parse(BindAddress)}).LoadOrCreate()

        ' Each secure listener gets its own TLS options - and with them its own
        ' certificate. This is the per-port certificate mechanism.
        Dim tlsPortOptions As PlccomMqttBrokerTlsOptions =
            PlccomMqttBrokerTlsOptions.CreateBuilder(perPortCertificate).Build()
        Dim wssPortOptions As PlccomMqttBrokerTlsOptions =
            PlccomMqttBrokerTlsOptions.CreateBuilder(defaultCertificate).Build()

        ' -- Step 2: start all four listeners on one broker -------------------
        Console.WriteLine("  Starting TCP, WS, TLS and WSS listeners on one broker ...")
        Dim broker As PlccomMqttBroker = New PlccomMqttBrokerBuilder().WithLicense(LicenseUser, LicenseSerial).
            WithListeners(New PlccomMqttBrokerListenerOptions() {
                PlccomMqttBrokerListenerOptions.Tcp("tcp", BindAddress, TcpPort),
                PlccomMqttBrokerListenerOptions.WebSocket("ws", BindAddress, WsPort),
                PlccomMqttBrokerListenerOptions.Tls("tls", BindAddress, TlsPort, tlsPortOptions),
                PlccomMqttBrokerListenerOptions.SecureWebSocket("wss", BindAddress, WssPort, wssPortOptions)
            }).
            Start()

        Try
            ' -- Step 3: report the endpoints ---------------------------------
            Console.WriteLine("  Broker is running with all four listener types:")
            Console.WriteLine("    plain TCP        : mqtt://" & BindAddress & ":" & TcpPort.ToString())
            Console.WriteLine("    plain WebSocket  : ws://" & BindAddress & ":" & WsPort.ToString() & "/mqtt")
            Console.WriteLine("    TLS              : mqtts://" & BindAddress & ":" & TlsPort.ToString() &
                "   (per-port certificate '" & SpecialAlias & "')")
            Console.WriteLine("    secure WebSocket : wss://" & BindAddress & ":" & WssPort.ToString() & "/mqtt" &
                "  (certificate '" & DefaultAlias & "')")
            Console.WriteLine()
            Console.WriteLine("  Success: one broker serves TCP/WS/TLS/WSS, and the TLS port presents its")
            Console.WriteLine("  own per-port certificate while the WSS port uses the other one.")
        Finally
            broker.Stop()
            Console.WriteLine("  Broker stopped.")
        End Try
    End Sub

End Module

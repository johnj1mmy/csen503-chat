# HTTP and HTTPS (Romario)

The whole chat runs on plain HTTP requests, and the same requests run over HTTPS when the
server is switched (`"Transport"` in `server/appsettings.json`, or the dashboard's HTTP | HTTPS button).

## The chat requests (`server/Protocols/Http/HttpChatEndpoints.cs`)
- **Send:** `POST /api/messages` with `clientMessageId`, `to`, `body`, `sentAtMs`. The response is the ack.
- **Receive:** `GET /api/poll` is a long poll: the server holds it until there's something new, or 3 s, then answers. The phone polls again at once.
- **Catch-up:** `GET /api/messages?after=N` fetches what a phone missed while offline.
- **Leaving:** a closed tab sends `/api/bye`. A phone that stops polling for 5 s is dropped (`server/Services/HttpSessions.cs`).

## What HTTPS adds (TLS 1.3, `server/Security/TlsCertificates.cs`)
1. **ClientHello / ServerHello:** each side sends an **X25519** public key share (ECDHE). Both compute the same secret; someone watching the Wi-Fi can't.
2. **Keys:** HKDF turns that secret into the session keys. A fresh key every connection (forward secrecy).
3. **Certificate + CertificateVerify:** the server proves who it is, signed by our local CA, which each phone installs once from the setup page.
4. **Finished**, then every request is encrypted with **AES-256-GCM** (`TLS_AES_256_GCM_SHA384`).

## Connection details panel (`client/js/connection-info.js`, `server/Protocols/Http/ConnectionInfoEndpoints.cs`)
- Tap **Connection details** in the chat: it shows the protocol, HTTP version, TLS version, cipher suite, key exchange, the server certificate and the live round-trip time.
- `GET /api/connection` reads the negotiated TLS values from the connection itself (`ITlsHandshakeFeature`).
- The server logs each new TLS connection once, e.g. `New TLS 1.3 connection from 192.168.1.20: TLS_AES_256_GCM_SHA384`.

## HTTP vs HTTPS
| | HTTP | HTTPS |
|---|---|---|
| Messages on the Wi-Fi | readable by anyone | encrypted |
| New connection | TCP only | TCP + one TLS handshake (a few ms) |
| After connecting | same speed | same speed |
| Phone setup | none | install our CA once |

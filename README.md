# CSEN 503 Real-Time Client-Server Messaging System

A chat app for phones on the same Wi-Fi. A laptop runs the **server** (ASP.NET Core, .NET 8).
Each phone opens the chat as a web page served by the laptop. Nothing has to be installed on the phones.

- **Two application-layer protocols: HTTP and HTTPS (TLS 1.3)**, switched with one setting. The whole chat runs on plain HTTP requests: a `POST` to send, an HTTP long poll to receive. No WebSocket or SignalR.
- **Extra features:** **registration and persistent storage** (SQL Server database), and **group chat**.
- **Reliable delivery:** no lost or duplicated messages, and missed messages appear by themselves after a phone reconnects.
- **Live dashboard:** a server metrics page with a QR code for joining, a 60-second throughput chart and the most active senders.
- **Connection details:** each phone can see exactly how it is connected: protocol, TLS version, cipher suite, key exchange, certificate and live round trip.

**Report (design document):** [`docs/report.pdf`](docs/report.pdf)

---

## Quick start: pull and run

You need **Git**, the **.NET 8 SDK** or newer (`dotnet --version`), and **SQL Server** (below).
To install the .NET 8 SDK on Windows, run this in a terminal:

```bash
winget install Microsoft.DotNet.SDK.8
```

### Windows (with Visual Studio)

Visual Studio already includes SQL Server LocalDB, so there's nothing else to install. In **Git Bash** or **PowerShell**:

```bash
git clone https://github.com/johnj1mmy/csen503-chat.git
cd csen503-chat/server
dotnet run
```

Or open `server/ChatServer.csproj` in Visual Studio and press the green **Run** button.

### Mac

SQL Server runs in Docker. Install [Docker Desktop](https://www.docker.com/products/docker-desktop/) (Apple chip: turn on *Settings → General → Use Rosetta*), open it, then in **Terminal**:

```bash
# once: start SQL Server (it then starts with Docker every time)
docker run -d --name csen503-sql --restart unless-stopped -e ACCEPT_EULA=Y -e 'MSSQL_SA_PASSWORD=Csen503-Chat!' -p 1433:1433 mcr.microsoft.com/mssql/server:2022-latest

# get the project and run it (wait ~30 s after starting SQL Server the first time)
git clone https://github.com/johnj1mmy/csen503-chat.git
cd csen503-chat/server
dotnet run
```

### Getting the latest changes later

```bash
cd csen503-chat
git pull
cd server
dotnet run
```

Stop the server with **Ctrl + C**. The first `dotnet run` downloads the SQL Server driver, so it needs internet once.

The terminal prints the address for phones and the dashboard link:

```
Database: CSEN503Chat on SQL Server (tables ready)
=== CSEN 503 chat server running over HTTP ===
  Phones:    http://192.168.1.23:5050
  Dashboard: http://localhost:5050/dashboard.html
```

1. On the laptop, open the **Dashboard**. It shows a QR code.
2. On each phone (same Wi-Fi), scan the code, then tap **Create account** the first time, or **Log in** after that.
3. To chat, type a username in "Start a chat with…". To make a group, tap the people icon, give it a name and list 2 or more members.

**Switching between HTTP and HTTPS**
- **The setting:** click **HTTP** or **HTTPS** at the top of the dashboard (on the laptop). The server saves `"Transport"` in `server/appsettings.json` and restarts itself in that mode, and the dashboard reopens on its new address. You can also edit that file by hand and restart. Phones can't switch it.
- **HTTP:** the chat is on `http://<laptop-ip>:5050`.
- **HTTPS:** the chat is on `https://<laptop-ip>:5050`. Port **5080** (plain HTTP) serves only the setup page, the dashboard and the results page. The dashboard's QR code opens the setup page, where each phone installs the certificate **once** and then taps **Open chat**.
  - **iPhone:** download → Settings → General → VPN & Device Management → install → Settings → General → About → Certificate Trust Settings → switch it on.
- **What each phone shows:** "Online over HTTP" or "Online over HTTPS (TLS 1.3)". The dashboard shows the protocol on the server node and counts connections per protocol.
- **Certificates:** the server makes its own local certificate authority and certificate in `server/chat-data/certs/`. The certificate is re-made automatically if the laptop's IP changes. Phones keep trusting it, because the authority stays the same.

**Notes**
- **macOS:** when asked *"accept incoming network connections?"*, click **Allow**. Port 5050 is used because macOS takes 5000 for AirPlay.
- **Data:** accounts, groups, messages and speed tests are in the SQL Server database `CSEN503Chat`. `server/chat-data/` only keeps the HTTPS certificates and the key that signs login tokens. (It is not called `data` because macOS ignores upper/lower case, and that would clash with the `Data` source folder.)
- **Wi-Fi:** phones must be on the same network as the laptop. Some extenders and hotspots block devices from reaching each other.

---

## Database

The server stores everything in a **SQL Server** database called `CSEN503Chat`. On its first start it **creates the database and all tables by itself** by running the T-SQL in [`server/Data/Sql/Schema.sql`](server/Data/Sql/Schema.sql). Nothing to set up by hand, and existing data is never touched.

| Table | What's in it |
|---|---|
| `Users` | username, PBKDF2 password hash, salt, created time |
| `Messages` | id (1, 2, 3…), clientMessageId (`UNIQUE`, stops duplicates), sender, recipient (user or `group:name`), body, times |
| `ChatGroups` | group name, creator, created time |
| `GroupMembers` | which users are in which group |
| `Measurements`, `MeasurementSamples` | phone speed tests and every timing in them |

**Which SQL Server it uses** (`ConnectionStrings` in `server/appsettings.json`):
- **Windows with Visual Studio:** `(localdb)\MSSQLLocalDB`. LocalDB comes with Visual Studio (the "ASP.NET and web development" or "Data storage and processing" workload), so just `dotnet run`, or press Run in Visual Studio. To see the data: **View → SQL Server Object Explorer → (localdb)\MSSQLLocalDB → Databases → CSEN503Chat**.
- **Mac (or Linux):** SQL Server running in Docker on `localhost:1433`. Install [Docker Desktop](https://www.docker.com/products/docker-desktop/) (on Apple silicon, turn on *Settings → General → Use Rosetta*), then once:
  ```bash
  docker run -d --name csen503-sql --restart unless-stopped \
    -e ACCEPT_EULA=Y -e 'MSSQL_SA_PASSWORD=Csen503-Chat!' \
    -p 1433:1433 mcr.microsoft.com/mssql/server:2022-latest
  ```
  Wait about 20 seconds, then `dotnet run`. To see the data, use the **SQL Server (mssql)** extension in VS Code with server `localhost`, user `sa`, password `Csen503-Chat!`.

To start fresh, delete the database (`DROP DATABASE CSEN503Chat;`). The server makes a new empty one on its next start.

---

## Repository layout

```
server/
  Program.cs                        startup: HTTP/HTTPS setting, services, endpoints
  appsettings.json                  Transport (Http/Https), ports, SQL Server connection strings
  Protocols/Http/HttpChatEndpoints.cs  THE CHAT PROTOCOL: POST /api/messages, GET /api/poll, ...
  Protocols/Http/ConnectionInfoEndpoints.cs  GET /api/connection (TLS details) + TLS connection log
  Security/TlsCertificates.cs       HTTPS: local certificate authority + server certificate
  Contracts/MessageContracts.cs     message formats
  Api/AccountApi.cs                 /api/register, /api/login, /api/me
  Api/GroupApi.cs                   /api/groups (list, create)
  Api/MeasurementApi.cs             /api/measurements (speed tests from phones)
  Data/                             storage in SQL Server
    Sql/Schema.sql                  T-SQL: creates the tables (run automatically)
    ChatDatabase.cs                 creates the database, opens connections
    MessageStore.cs, UserStore.cs, GroupStore.cs, Models/
  Services/
    ChatService.cs                  validate, store, de-duplicate, catch-up
    HttpSessions.cs                 which phones are connected (still polling), drops silent ones
    ChangeNotifier.cs               wakes waiting polls when something new happens
    AuthService.cs                  password hashing (PBKDF2) and signed login tokens
    GroupService.cs                 group rules
    ConnectionManager.cs, MetricsService.cs, NetworkInfo.cs, UserNames.cs
client/
  index.html, css/                  chat page (login, chats, groups)
  js/chat.js                        UI, outbox, catch-up, de-duplication
  js/transport-http.js              the phone side of the HTTP chat protocol
  js/connection-info.js             "Connection details" panel
  js/auth.js, js/groups.js, js/api.js
  dashboard.html, js/dashboard.js   live metrics (fetched every second), 60 s chart, network view, QR code
  setup.html, js/setup.js           HTTPS: certificate install page for phones
  measure.html, js/measure.js       speed test that runs on a phone
  results.html, js/results.js       table of all speed tests, for the report
  js/lib/, fonts/                   QR code library and fonts (works without internet)
tools/measure.mjs                   scripted measurements used in the report
docs/report.pdf                     design document (report-source/ rebuilds it)
docs/protocols.md                   HTTP vs HTTPS and the TLS 1.3 handshake, in short
docs/groups-and-dashboard.md        group chat design and how each metric is calculated
```

---

## How the requirements are met

| Requirement | How |
|---|---|
| **No loss** | Each message waits in the phone's outbox until the server acks it, and is resent after a reconnect. The server inserts it into the database before acking. |
| **No duplication** | Each message carries a random `clientMessageId`. The server stores each id once; a resend gets the same ack with `duplicate: true`. Phones ignore a server id they already have. |
| **Offline sync** | Stored messages get increasing server ids. After reconnecting, the phone asks for everything after the last id it had. |
| **Encapsulation** | Every message is its own HTTP request with a JSON body, and `Content-Length` marks where it ends. Quotes, `\`, `\n` typed as text, Arabic and real new lines arrive unchanged, and fast messages never merge. |
| **Receiving instantly** | Long polling: the server holds each `GET /api/poll` until there's something new for that user, then answers right away. The phone immediately polls again. |
| **Closed sockets** | A closed tab ends its session at once (`/api/bye`). A phone that stops polling (airplane mode) is dropped after 5 s of silence, about 9 s in total. Everyone else keeps chatting. |
| **HTTP vs HTTPS** | Same HTTP messages; in HTTPS mode they travel inside TLS 1.3 records (X25519 key exchange, ECDSA certificate, AES-256-GCM). Verified with `openssl s_client`. |
| **Registration** | Passwords are hashed with PBKDF2-SHA256 (100,000 iterations, random salt per user). Login tokens are HMAC-signed and still valid after a restart. |
| **Group chat** | One stored copy per group message, pushed to every member. Sync includes the user's groups, so an offline member gets each missed message once. |

### The chat requests

| Request | What it does |
|---|---|
| `POST /api/messages` | Send one message (`clientMessageId`, `to`, `body`, `sentAtMs`). The response is the ack. |
| `GET /api/poll?session=…&after=N&presence=…&groups=…` | Long poll: answers as soon as there are new messages, a presence change or a new group, or after 3 s. |
| `GET /api/messages?after=N` | Catch-up after being offline. |
| `POST /api/bye`, `POST /api/rtt` | Tab closing, and round-trip reports for the dashboard. |

Full field-by-field details are in the [report](docs/report.pdf).

---

## Measuring performance

**On real phones, which includes distance:** on each phone tap **Speed test** in the chat list, or open `/measure.html`.
- **Running it:** enter where the phone is (e.g. "next to hotspot, 1 m" or "far room, 15 m") and tap **Run test**. It times 30 real messages over the Wi-Fi.
- **Results:** every run appears at `http://localhost:5050/results.html` on the laptop (port 5080 in HTTPS mode), with **Copy table** for the report.

**Scripted, on the laptop:**

```bash
cd tools
node measure.mjs http://localhost:5050 results-http.json
# in HTTPS mode (download the certificate first):
curl -o ca.crt http://localhost:5080/ca.crt
NODE_EXTRA_CA_CERTS=ca.crt node measure.mjs https://localhost:5050 results-https.json
```

It needs no packages and measures:
- **New connection:** time for each mode (shows the TLS handshake cost).
- **Per message:** round trip for each mode.
- **One-to-one vs group:** delivery time.
- **Load:** round trip with 2–16 clients chatting at once.

---

## Demo-day checklist
- Use the same laptop, phones and hotspot as your test run, and make sure every phone can open the page.
- Set each phone's auto-lock to about 10 minutes.
- Create an account on each phone before the demo starts.
- For the HTTPS demo, install the certificate on every phone beforehand from the setup page.
- Airplane-mode test: turn it on, have others send, turn it off. Don't touch the app. The connection count drops a few seconds after a phone goes offline.

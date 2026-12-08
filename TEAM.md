# Team split

Each member owns one area, commits it from **their own GitHub account**, and must be able
to explain it in the oral defense.

| Member | Area | Files |
|---|---|---|
| **John (lead)** | Startup, shared formats, chat page look, report and measurements | `server/Api/MeasurementApi.cs`, `server/Data/Models/Measurement.cs`, `client/measure.html`, `client/js/measure.js`, `client/results.html`, `client/js/results.js`, `client/css/results.css`, `server/Program.cs`, `server/ChatServer.csproj`, `server/appsettings.json`, `server/Contracts/MessageContracts.cs`, `server/Services/UserNames.cs`, `client/index.html`, `client/css/style.css`, `client/css/fonts.css`, `client/fonts/`, `tools/`, `docs/report.pdf`, `docs/report-source/`, `README.md`, `TEAM.md` |
| **Ahmed** | Database, registration and client reliability | `server/Data/Sql/Schema.sql`, `server/Data/ChatDatabase.cs`, `server/Data/MessageStore.cs`, `server/Data/UserStore.cs`, `server/Data/Models/ChatMessage.cs`, `server/Data/Models/UserAccount.cs`, `server/Services/AuthService.cs`, `server/Api/AccountApi.cs`, `client/js/chat.js`, `client/js/auth.js`, `client/js/api.js` |
| **Romario** | The HTTP/HTTPS chat protocol and connections | `server/Protocols/Http/HttpChatEndpoints.cs`, `server/Services/HttpSessions.cs`, `server/Services/ChangeNotifier.cs`, `server/Security/TlsCertificates.cs`, `client/js/transport-http.js`, `client/setup.html`, `client/js/setup.js`, `client/css/setup.css`, `server/Services/ChatService.cs`, `server/Services/ConnectionManager.cs`, `server/Protocols/Http/ConnectionInfoEndpoints.cs`, `client/js/connection-info.js`, `docs/protocols.md` |
| **Michael** | Group chat, metrics and dashboard | `server/Data/GroupStore.cs`, `server/Data/Models/ChatGroup.cs`, `server/Services/GroupService.cs`, `server/Api/GroupApi.cs`, `server/Services/MetricsService.cs`, `server/Services/NetworkInfo.cs`, `client/js/groups.js`, `client/dashboard.html`, `client/css/dashboard.css`, `client/js/dashboard.js`, `client/js/lib/qrcode.js`, `docs/groups-and-dashboard.md` |

## Order of pull requests

The parts depend on each other, so the server only builds once all four are merged. Merge in this order:

1. **Ahmed:** database + registration
2. **Michael:** groups + dashboard
3. **Romario:** HTTP/HTTPS protocols
4. **John:** the full `Program.cs`, updated `Contracts`/`UserNames`, the chat page, report and tools.

Then start SQL Server (README, "Database") and `cd server && dotnet run` works.

## Oral defense: what each person should be able to explain

- **John:** how the server starts and wires everything (`Program.cs`); how the `Transport` setting and the dashboard switch change HTTP/HTTPS; the three performance metrics, the phone speed test, and what the results show.
- **Ahmed:** the database: the six tables in `Schema.sql`, their keys (`PRIMARY KEY`, `UNIQUE` on `ClientMessageId`, `FOREIGN KEY`s), and how the server creates the database by itself; why a message is inserted before the ack; how `clientMessageId` stops duplicates; how passwords are hashed (PBKDF2 + salt) and how login tokens are signed; how the outbox and catch-up (`GET /api/messages?after=N`) give no loss and offline sync.
- **Romario:** HTTP vs HTTPS. Know every request we use (`POST /api/messages`, the `GET /api/poll` long poll, catch-up) with its fields, and how a dead phone is detected (no poll for 5 s). Know **the TLS 1.3 handshake and key exchange**: ClientHello/ServerHello key shares, X25519 ECDHE, certificate + CertificateVerify, Finished, AES-256-GCM records. Also why phones install our CA, and how the Connection details panel reads the negotiated TLS values (`ConnectionInfoEndpoints.cs`). Summary: `docs/protocols.md`.
- **Michael:** how a group message is stored once and returned to every member's poll; why an offline member gets it exactly once; which metrics the dashboard shows and how each is calculated, including the 60-second chart kept on the server. Summary: `docs/groups-and-dashboard.md`.

## Rules
- **Commit from your own account:** check that `git config user.email` matches your GitHub email.
- **Work on a branch:** use your own branch and open a pull request into `main`. Another member reviews it.
- **Read the README:** everyone reads "How the requirements are met" in `README.md`, because the TA can ask anyone about any part.

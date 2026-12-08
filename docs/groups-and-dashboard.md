# Groups and dashboard (Michael)

## Group chat (`server/Services/GroupService.cs`, `server/Data/GroupStore.cs`, `client/js/groups.js`)
- A group has a name and at least 3 members (the creator included). It is saved in `ChatGroups` and `GroupMembers`.
- A group message is sent to `group:<name>` and **stored once**, not once per member.
- Each member's poll returns messages addressed to them **or to a group they're in**, so an offline member gets every missed group message exactly once when they come back.
- Group messages never show in one-to-one chats, because the phone files each message under its `to`.
- **Limits:** no adding or removing members after creation, no group admins.

## Live dashboard (`client/dashboard.html`, `client/js/dashboard.js`, `server/Services/MetricsService.cs`)
The dashboard fetches `GET /api/metrics` every second, so nothing needs reloading.

| Metric | How it's calculated |
|---|---|
| Active connections | phones currently polling, split by HTTP / HTTPS |
| Throughput | messages in the last 5 s ÷ 5 |
| Last 60 s chart | one bar per second, counted on the server so every dashboard shows the same minute |
| Peak | highest throughput seen since the server started |
| Data rate | message bytes in the last 5 s ÷ 5 |
| Round-trip time | average send→ack time phones reported in the last 30 s |
| Most active | top 5 senders since the server started |
| Connects / disconnects | totals since start |

The network view draws every connected phone around the server, with a pulse for each message.

# Glossary

| Term | Plain-language meaning |
|---|---|
| **Webhook** | An HTTP request one system sends to another to say "something happened". Like a text message between servers. |
| **Endpoint** | The URL that receives webhooks, owned by the customer. |
| **Event** | The fact being reported ("invoice.paid"), with its data (payload). In RelayGrid events never change once accepted. |
| **Delivery** | The job of getting one event to one endpoint. One event with three subscribed endpoints has three deliveries. |
| **Attempt** | One try at a delivery. A delivery can take several attempts. |
| **Accepted vs delivered** | *Accepted* means RelayGrid has stored the event safely. *Delivered* means the endpoint confirmed it with a 2xx response. |
| **Message broker** | Software (here RabbitMQ) that passes messages between services so they don't have to call each other directly or be online at the same time. |
| **Durable job record** | A row in the database describing work to do, its status and when to try next. It survives crashes. |
| **Worker** | A background process that picks up jobs and performs them. |
| **Lease** | A time-limited claim a worker places on a job: "this is mine for 60 seconds". If the worker dies, the lease runs out and another worker can take the job. |
| **Fencing token** | A number that goes up every time a job is claimed. A worker whose lease expired holds an old number, so its late updates are refused. |
| **Idempotency** | Doing something twice has the same effect as doing it once. An idempotency key lets a client safely retry a request. |
| **At-least-once delivery** | Every event will arrive, but occasionally more than once. Receivers should deduplicate using `webhook-id`. |
| **Exactly-once** | Every event arrives exactly one time. Not achievable over unreliable networks without the receiver's cooperation; RelayGrid does not promise it. |
| **Retry backoff** | Waiting longer after each failed attempt (e.g. 30 s, 1 min, 2 min …) so a struggling receiver can recover. |
| **Jitter** | Adding randomness to retry waits so many retries don't all fire at the same instant. |
| **Retry storm** | When many clients retry at once and overload a recovering service. Jitter and limits prevent it. |
| **Dead-letter queue (DLQ)** | Where items go after all retries fail, so they can be inspected and replayed rather than lost. |
| **Replay** | Deliberately sending a failed or dead-lettered delivery again. |
| **Poison message** | A message that always crashes its consumer (e.g. malformed). It is moved aside instead of being retried forever. |
| **Transactional outbox** | Saving "messages to send" in the same database transaction as the business change, then sending them afterwards, so no message is lost or sent for a change that never happened. |
| **Inbox** | A record of messages already processed, so duplicates are ignored. |
| **Tenant** | One customer account. All of a tenant's data is invisible to other tenants. |
| **Tenant isolation** | The guarantee that one tenant can never read or change another tenant's data. |
| **Rate limiting** | Capping how many requests a tenant can make per second. |
| **Token bucket** | A rate-limiting method: a bucket refills with tokens at a steady rate; each request spends one; an empty bucket means "slow down" (HTTP 429). |
| **Quota** | A larger allowance over a longer period, e.g. 500 events per day. |
| **SSRF** (server-side request forgery) | Tricking a server into making requests to places it shouldn't, such as internal networks or cloud metadata services. |
| **HMAC signature** | A code computed from the message and a shared secret, proving who sent it and that it wasn't altered. |
| **Correlation ID** | An id attached to a request and everything it causes, so logs from different services can be connected. |
| **Distributed tracing** | Recording the timing of each step of a request as it crosses services, shown as a timeline (trace) of spans. |
| **OpenTelemetry (OTel)** | An open standard and set of libraries for producing traces, metrics and logs. |
| **Health / readiness check** | *Live*: the process is running. *Ready*: it can do useful work right now. |
| **Graceful shutdown** | Finishing or handing back in-flight work before a process stops. |
| **Schema (database)** | A named area inside a database. Each RelayGrid service owns its own schema. |

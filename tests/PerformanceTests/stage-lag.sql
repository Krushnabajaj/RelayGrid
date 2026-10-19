-- Where did the time go? Per-stage lag for one load-test tenant, from timestamps RelayGrid stores anyway.
-- Usage (prints the tenant at the end of a k6 run):
--   docker exec -i relaygrid-postgres-1 psql -U <POSTGRES_ADMIN_USER> -d relaygrid -v tenant=<tenant-id> < tests/PerformanceTests/stage-lag.sql
-- Each stage's "span" is first-to-last; a span much longer than the k6 run means that stage could not keep up.

\echo '1. Webhook Service outbox → RabbitMQ → Job Service inbox (delivery.requested)'
SELECT count(*) AS messages,
       percentile_cont(ARRAY[0.5, 0.95]) WITHIN GROUP (ORDER BY extract(epoch FROM o.published_at - o.created_at)) AS relay_lag_s,
       percentile_cont(ARRAY[0.5, 0.95]) WITHIN GROUP (ORDER BY extract(epoch FROM i.processed_at - o.published_at)) AS consume_lag_s,
       extract(epoch FROM max(o.published_at) - min(o.published_at)) AS publish_span_s,
       extract(epoch FROM max(i.processed_at) - min(i.processed_at)) AS consume_span_s
FROM webhooks.outbox o
LEFT JOIN jobs.inbox i ON i.message_id = o.id
WHERE o.message_type = 'delivery.requested' AND (o.payload ->> 'tenantId')::uuid = :'tenant';

\echo '2. Job created → first attempt started → finished'
SELECT count(*) AS jobs,
       percentile_cont(ARRAY[0.5, 0.95]) WITHIN GROUP (ORDER BY extract(epoch FROM x.started_at - j.created_at)) AS claim_lag_s,
       percentile_cont(ARRAY[0.5, 0.95]) WITHIN GROUP (ORDER BY extract(epoch FROM x.finished_at - x.started_at)) AS attempt_s,
       extract(epoch FROM max(x.started_at) - min(x.started_at)) AS start_span_s
FROM jobs.jobs j
JOIN LATERAL (SELECT min(started_at) AS started_at, min(finished_at) AS finished_at FROM jobs.job_executions e WHERE e.job_id = j.id) x ON true
WHERE j.tenant_id = :'tenant';

\echo '3. Job Service outbox → RabbitMQ → Webhook Service inbox (attempt results)'
SELECT count(*) AS messages,
       percentile_cont(ARRAY[0.5, 0.95]) WITHIN GROUP (ORDER BY extract(epoch FROM o.published_at - o.created_at)) AS relay_lag_s,
       percentile_cont(ARRAY[0.5, 0.95]) WITHIN GROUP (ORDER BY extract(epoch FROM i.processed_at - o.published_at)) AS consume_lag_s,
       extract(epoch FROM max(i.processed_at) - min(i.processed_at)) AS consume_span_s
FROM jobs.outbox o
LEFT JOIN webhooks.inbox i ON i.message_id = o.id
WHERE (o.payload ->> 'tenantId')::uuid = :'tenant';

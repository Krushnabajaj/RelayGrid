// Every key starts with the session's key prefix, so switching keys can never show another tenant's cached data.
export const queryKeys = {
  health: ["health"] as const,
  endpoints: (tenant: string) => [tenant, "endpoints"] as const,
  endpointPage: (tenant: string, cursor: string | null) => [tenant, "endpoints", "page", cursor] as const,
  endpointCount: (tenant: string) => [tenant, "endpoints", "count"] as const,
  endpoint: (tenant: string, id: string) => [tenant, "endpoints", "detail", id] as const,
  subscriptions: (tenant: string, id: string) => [tenant, "endpoints", "detail", id, "subscriptions"] as const,
  events: (tenant: string) => [tenant, "events"] as const,
  eventCount: (tenant: string) => [tenant, "events", "count"] as const,
  eventPage: (tenant: string, eventType: string | null, cursor: string | null, limit: number) =>
    [tenant, "events", "page", eventType, cursor, limit] as const,
  event: (tenant: string, id: string) => [tenant, "events", "detail", id] as const,
  deliveries: (tenant: string) => [tenant, "deliveries"] as const,
  deliveryPage: (tenant: string, filters: string, cursor: string | null, limit: number) =>
    [tenant, "deliveries", "page", filters, cursor, limit] as const,
  delivery: (tenant: string, id: string) => [tenant, "deliveries", "detail", id] as const,
  stats: (tenant: string, window: string) => [tenant, "stats", window] as const,
  queue: (tenant: string) => [tenant, "queue"] as const,
  jobs: (tenant: string) => [tenant, "jobs"] as const,
  jobPage: (tenant: string, state: string | null, before: string | null) => [tenant, "jobs", "page", state, before] as const,
  job: (tenant: string, id: string) => [tenant, "jobs", "detail", id] as const,
  workers: ["workers"] as const,
  scenarios: (tenant: string) => [tenant, "scenarios"] as const,
  scenario: (tenant: string, id: string) => [tenant, "scenarios", "detail", id] as const,
  scenarioRequests: (tenant: string, id: string) => [tenant, "scenarios", "detail", id, "requests"] as const,
};

import { useNavigate } from "react-router";
import { useMutation, useQueryClient } from "@tanstack/react-query";
import { createEndpoint } from "../../api/endpoints";
import { queryKeys } from "../../api/queryKeys";
import { PageHeader } from "../../components/PageHeader";
import { handOffSecret } from "../../lib/secretHandoff";
import { useTenant } from "../../lib/TenantContext";
import { useDocumentTitle } from "../../lib/useDocumentTitle";
import { EndpointForm, emptyEndpointForm, type EndpointFormValues } from "./EndpointForm";

export function EndpointNew() {
  useDocumentTitle("New endpoint");
  const { tenant } = useTenant();
  const navigate = useNavigate();
  const queryClient = useQueryClient();

  const create = useMutation({
    mutationFn: (values: EndpointFormValues) =>
      createEndpoint({
        url: values.url.trim(),
        description: values.description.trim() === "" ? null : values.description.trim(),
        timeoutMs: values.timeoutMs.trim() === "" ? null : Number(values.timeoutMs),
        retryPolicy: values.retryPolicy,
      }),
    onSuccess: async (endpoint) => {
      if (endpoint.signingSecret) handOffSecret(endpoint.id, endpoint.signingSecret);
      await queryClient.invalidateQueries({ queryKey: queryKeys.endpoints(tenant) });
      navigate(`/app/endpoints/${endpoint.id}`, { state: { created: true } });
    },
  });

  return (
    <>
      <PageHeader
        title="New endpoint"
        back={{ to: "/app/endpoints", label: "Endpoints" }}
        lede="Register a URL you own. After creating it, subscribe it to the event types it should receive."
      />
      <EndpointForm
        initial={emptyEndpointForm}
        submitLabel="Create endpoint"
        submittingLabel="Creating…"
        onSubmit={(values) => create.mutateAsync(values)}
        onCancel={() => navigate("/app/endpoints")}
      />
    </>
  );
}

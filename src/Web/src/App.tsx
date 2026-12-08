import { Route, Routes } from "react-router";
import { AppShell } from "./layouts/AppShell";
import { PublicLayout } from "./layouts/PublicLayout";
import { Landing } from "./pages/Landing";
import { Architecture } from "./pages/Architecture";
import { NotFound } from "./pages/NotFound";
import { Overview } from "./pages/app/Overview";
import { EndpointsList } from "./pages/app/EndpointsList";
import { EndpointNew } from "./pages/app/EndpointNew";
import { EndpointDetail } from "./pages/app/EndpointDetail";
import { EventsList } from "./pages/app/EventsList";
import { EventDetail } from "./pages/app/EventDetail";
import { SendEvent } from "./pages/app/SendEvent";
import { SettingsPage } from "./pages/app/Settings";
import { DeliveriesList } from "./pages/app/DeliveriesList";
import { DeliveryDetail } from "./pages/app/DeliveryDetail";
import { Jobs } from "./pages/app/Jobs";
import { JobDetail } from "./pages/app/JobDetail";
import { Observability } from "./pages/app/Observability";
import { More } from "./pages/app/More";
import { Simulator } from "./pages/app/Simulator";
import { SimulatorDetail } from "./pages/app/SimulatorDetail";
import { Demo } from "./pages/app/Demo";

export function App() {
  return (
    <Routes>
      <Route element={<PublicLayout />}>
        <Route index element={<Landing />} />
        <Route path="architecture" element={<Architecture />} />
      </Route>
      <Route path="app" element={<AppShell />}>
        <Route index element={<Overview />} />
        <Route path="endpoints" element={<EndpointsList />} />
        <Route path="endpoints/new" element={<EndpointNew />} />
        <Route path="endpoints/:id" element={<EndpointDetail />} />
        <Route path="events" element={<EventsList />} />
        <Route path="events/send" element={<SendEvent />} />
        <Route path="events/:id" element={<EventDetail />} />
        <Route path="deliveries" element={<DeliveriesList />} />
        <Route path="deliveries/:id" element={<DeliveryDetail />} />
        <Route path="jobs" element={<Jobs />} />
        <Route path="jobs/:id" element={<JobDetail />} />
        <Route path="observability" element={<Observability />} />
        <Route path="simulator" element={<Simulator />} />
        <Route path="simulator/:id" element={<SimulatorDetail />} />
        <Route path="demo" element={<Demo />} />
        <Route path="settings" element={<SettingsPage />} />
        <Route path="more" element={<More />} />
        <Route path="*" element={<NotFound inApp />} />
      </Route>
      <Route element={<PublicLayout />}>
        <Route path="*" element={<NotFound />} />
      </Route>
    </Routes>
  );
}

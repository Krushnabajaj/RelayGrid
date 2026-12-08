import { Activity, Cpu, FlaskConical, Inbox, LayoutDashboard, ListChecks, Menu, PlayCircle, Settings, Webhook, type LucideIcon } from "lucide-react";

export interface NavItem {
  to: string;
  label: string;
  icon: LucideIcon;
  end?: boolean;
}

// Only screens backed by a real API (DESIGN_SYSTEM §6). Policies (an admin API) is not built yet.
export const navGroups: { title: string; items: NavItem[] }[] = [
  {
    title: "Deliver",
    items: [
      { to: "/app", label: "Overview", icon: LayoutDashboard, end: true },
      { to: "/app/events", label: "Events", icon: Inbox },
      { to: "/app/endpoints", label: "Endpoints", icon: Webhook },
      { to: "/app/deliveries", label: "Deliveries", icon: ListChecks },
    ],
  },
  {
    title: "Test",
    items: [
      { to: "/app/demo", label: "Guided demo", icon: PlayCircle },
      { to: "/app/simulator", label: "Simulator", icon: FlaskConical },
    ],
  },
  {
    title: "Operate",
    items: [
      { to: "/app/jobs", label: "Jobs", icon: Cpu },
      { to: "/app/observability", label: "Observability", icon: Activity },
    ],
  },
  {
    title: "Configure",
    items: [{ to: "/app/settings", label: "Settings", icon: Settings }],
  },
];

/** Bottom tab bar under 768 px: the most-used screens, the rest under More. */
export const tabItems: NavItem[] = [
  { to: "/app", label: "Overview", icon: LayoutDashboard, end: true },
  { to: "/app/deliveries", label: "Deliveries", icon: ListChecks },
  { to: "/app/events", label: "Events", icon: Inbox },
  { to: "/app/more", label: "More", icon: Menu },
];

export const moreItems: NavItem[] = navGroups
  .flatMap((g) => g.items)
  .filter((item) => !tabItems.some((t) => t.to === item.to));

/** Author and project links used in the public footer. Change them here; nothing else hard-codes them. */
export const links = {
  repo: "https://github.com/Krushnabajaj/RelayGrid",
  github: "https://github.com/Krushnabajaj",
  linkedin: "https://www.linkedin.com/in/krushna-bajaj/",
  portfolio: "https://krushnabajaj.vercel.app",
  email: "krushnabajaj12@gmail.com",
} as const;

export const repoFile = (path: string) => `${links.repo}/blob/main/${path}`;

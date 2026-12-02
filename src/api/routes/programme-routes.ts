import type { FastifyInstance } from "fastify";
import type { Services } from "../../application/services.js";
import { actorOf, created, idParam } from "../http.js";

export function settingsRoutes(app: FastifyInstance, { settings }: Services): void {
  app.get("/api/settings", async () => settings.get());
  app.put("/api/settings", async (request) => settings.update(actorOf(request), request.body));
}

export function categoryRoutes(app: FastifyInstance, { categories }: Services): void {
  const base = "/api/categories";
  app.get(base, async (request) => categories.list(request.query));
  app.get(`${base}/:id`, async (request) => categories.get(idParam(request)));
  app.post(base, async (request, reply) => created(reply, base, await categories.create(actorOf(request), request.body)));
  app.put(`${base}/:id`, async (request) => categories.rename(actorOf(request), idParam(request), request.body));
}

export function tierRoutes(app: FastifyInstance, { tiers }: Services): void {
  const base = "/api/tiers";
  app.get(base, async (request) => tiers.list(request.query));
  app.get(`${base}/:id`, async (request) => tiers.get(idParam(request)));
  app.post(base, async (request, reply) => {
    const change = await tiers.create(actorOf(request), request.body);
    return reply.code(201).header("location", `${base}/${change.tier.id}`).send(change);
  });
  app.put(`${base}/:id`, async (request) => tiers.update(actorOf(request), idParam(request), request.body));
  app.delete(`${base}/:id`, async (request) => tiers.delete(actorOf(request), idParam(request)));
}

export function earningRuleRoutes(app: FastifyInstance, { earningRules }: Services): void {
  const base = "/api/earning-rules";
  app.get(base, async (request) => earningRules.list(request.query));
  app.get(`${base}/:id`, async (request) => earningRules.get(idParam(request)));
  app.post(base, async (request, reply) => created(reply, base, await earningRules.create(actorOf(request), request.body)));
  app.put(`${base}/:id`, async (request) => earningRules.update(actorOf(request), idParam(request), request.body));
  app.post(`${base}/:id/activate`, async (request) => earningRules.activate(actorOf(request), idParam(request)));
  app.post(`${base}/:id/retire`, async (request) => earningRules.retire(actorOf(request), idParam(request)));
}

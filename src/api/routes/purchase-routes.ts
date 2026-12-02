import type { FastifyInstance } from "fastify";
import type { Services } from "../../application/services.js";
import { actorOf, created, idParam } from "../http.js";

export function purchaseRoutes(app: FastifyInstance, { purchases }: Services): void {
  const base = "/api/purchases";
  app.get(base, async (request) => purchases.list(request.query));
  app.get(`${base}/:id`, async (request) => purchases.get(idParam(request)));
  app.post(base, async (request, reply) => created(reply, base, await purchases.record(actorOf(request), request.body)));
  app.post(`${base}/quote`, async (request) => purchases.quote(request.body));
  app.post(`${base}/:id/returns`, async (request, reply) => {
    const id = idParam(request);
    const result = await purchases.return(actorOf(request), id, request.body);
    return reply.code(201).header("location", `${base}/${id}`).send(result);
  });
}

export function redemptionRoutes(app: FastifyInstance, { redemptions }: Services): void {
  const base = "/api/redemptions";
  app.get(base, async (request) => redemptions.list(request.query));
  app.get(`${base}/:id`, async (request) => redemptions.get(idParam(request)));
  app.post(base, async (request, reply) => created(reply, base, await redemptions.redeem(actorOf(request), request.body)));
}

export function jobRoutes(app: FastifyInstance, { dailyJob }: Services): void {
  const base = "/api/jobs/daily-runs";
  app.get(base, async (request) => dailyJob.list(request.query));
  app.get(`${base}/:id`, async (request) => dailyJob.get(idParam(request)));
  app.post(base, async (request, reply) => created(reply, base, await dailyJob.run(actorOf(request))));
}

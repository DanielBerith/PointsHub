import type { FastifyInstance } from "fastify";
import type { Services } from "../../application/services.js";
import { actorOf, created, idParam } from "../http.js";

export function memberRoutes(app: FastifyInstance, { members }: Services): void {
  const base = "/api/members";
  app.get(base, async (request) => members.list(request.query));
  app.get(`${base}/:id`, async (request) => members.get(idParam(request)));
  app.post(base, async (request, reply) => created(reply, base, await members.create(actorOf(request), request.body)));
  app.put(`${base}/:id`, async (request) => members.rename(actorOf(request), idParam(request), request.body));
  app.post(`${base}/:id/suspend`, async (request) => members.suspend(actorOf(request), idParam(request), request.body));
  app.post(`${base}/:id/reactivate`, async (request) => members.reactivate(actorOf(request), idParam(request)));
  app.post(`${base}/:id/close`, async (request) => members.close(actorOf(request), idParam(request), request.body));
  app.get(`${base}/:id/balance`, async (request) => members.balance(idParam(request)));
  app.get(`${base}/:id/ledger`, async (request) => members.ledger(idParam(request), request.query));
  app.get(`${base}/:id/lots`, async (request) => members.lots(idParam(request), request.query));
}

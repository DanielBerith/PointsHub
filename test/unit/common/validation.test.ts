import { describe, expect, it } from "vitest";
import { z } from "zod";
import { RequestValidationError } from "../../../src/application/common/errors.js";
import {
  checkDateRange,
  code,
  date,
  fieldName,
  id,
  integer,
  list,
  number,
  object,
  oneOf,
  optionalDate,
  optionalId,
  optionalText,
  pagingShape,
  parse,
  query,
  text,
} from "../../../src/application/common/validation.js";

function errorsOf(schema: z.ZodType, input: unknown): Record<string, string[]> {
  try {
    parse(schema, input);
    return {};
  } catch (error) {
    expect(error).toBeInstanceOf(RequestValidationError);
    return (error as RequestValidationError).errors;
  }
}

describe("text fields", () => {
  const schema = object({ name: text(10) });

  it("are trimmed", () => {
    expect(parse(schema, { name: "  Member A  " })).toEqual({ name: "Member A" });
  });

  it.each([undefined, null, "", "   "])("are required: %j", (value) => {
    expect(errorsOf(schema, { name: value })).toEqual({ name: ["Required."] });
  });

  it("have a maximum length after trimming", () => {
    expect(errorsOf(schema, { name: "12345678901" })).toEqual({ name: ["Must be at most 10 characters."] });
    expect(parse(schema, { name: " 1234567890 " })).toEqual({ name: "1234567890" });
  });

  it("can have a minimum length", () => {
    const justified = object({ reason: text({ max: 100, min: 20 }) });
    expect(errorsOf(justified, { reason: "Too short." })).toEqual({ reason: ["Must be at least 20 characters."] });
    expect(errorsOf(justified, { reason: " " })).toEqual({ reason: ["Required."] });
  });

  it("must be text", () => {
    expect(errorsOf(schema, { name: 12 })).toEqual({ name: ["Must be text."] });
  });

  it("can be optional, with blank meaning none", () => {
    const optional = object({ notes: optionalText(5) });
    expect(parse(optional, {})).toEqual({ notes: null });
    expect(parse(optional, { notes: "  " })).toEqual({ notes: null });
    expect(parse(optional, { notes: " ok " })).toEqual({ notes: "ok" });
    expect(errorsOf(optional, { notes: "too long" })).toEqual({ notes: ["Must be at most 5 characters."] });
  });
});

describe("codes", () => {
  it.each(["GROCERY-2X", "abc-123", "X"])("accept letters, digits and dashes: %s", (value) => {
    expect(errorsOf(object({ code: code(20) }), { code: value })).toEqual({});
  });

  it.each(["GROCERY 2X", "GROCERY_2X", "GROCERY.2X", "ÄBC"])("reject anything else: %s", (value) => {
    expect(errorsOf(object({ code: code(20) }), { code: value })).toEqual({ code: ["Can only contain letters, digits and dashes."] });
  });

});

describe("numbers", () => {
  it("report the first rule broken", () => {
    const amount = object({ amount: number({ min: 0, max: 1000, decimals: 2 }) });
    expect(errorsOf(amount, { amount: 0 })).toEqual({ amount: ["Must be greater than 0."] });
    expect(errorsOf(amount, { amount: 1000.01 })).toEqual({ amount: ["Must be at most 1000."] });
    expect(errorsOf(amount, { amount: 1.234 })).toEqual({ amount: ["Can have at most 2 decimals."] });
    expect(errorsOf(amount, { amount: 999.99 })).toEqual({});
  });

  it("can include the minimum", () => {
    const score = object({ score: number({ min: 0, minInclusive: true, max: 10, decimals: 1 }) });
    expect(errorsOf(score, { score: 0 })).toEqual({});
    expect(errorsOf(score, { score: -0.5 })).toEqual({ score: ["Must be at least 0."] });
  });

  it("must be numbers, not text", () => {
    expect(errorsOf(object({ amount: number() }), { amount: "12" })).toEqual({ amount: ["Must be a number."] });
    expect(errorsOf(object({ amount: number() }), {})).toEqual({ amount: ["Required."] });
  });

  it("can be whole numbers in a range", () => {
    const quantity = object({ quantity: integer(1, 100) });
    expect(errorsOf(quantity, { quantity: 101 })).toEqual({ quantity: ["Must be between 1 and 100."] });
    expect(errorsOf(quantity, { quantity: 2.5 })).toEqual({ quantity: ["Must be a whole number."] });
  });

  it("include positive ids", () => {
    const schema = object({ memberId: id() });
    expect(errorsOf(schema, { memberId: 0 })).toEqual({ memberId: ["Must be a positive number."] });
    expect(errorsOf(schema, { memberId: null })).toEqual({ memberId: ["Required."] });
    expect(parse(schema, { memberId: 7 })).toEqual({ memberId: 7 });
  });

  it("can leave out an id, which then means none", () => {
    const schema = object({ categoryId: optionalId() });
    expect(parse(schema, {})).toEqual({ categoryId: null });
    expect(parse(schema, { categoryId: 3 })).toEqual({ categoryId: 3 });
    expect(errorsOf(schema, { categoryId: -3 })).toEqual({ categoryId: ["Must be a positive number."] });
  });
});

describe("choices and dates", () => {
  it("name the allowed choices", () => {
    const schema = object({ status: oneOf(["Active", "Suspended"]) });
    expect(errorsOf(schema, { status: "Gone" })).toEqual({ status: ["Must be one of: Active, Suspended."] });
    expect(errorsOf(schema, {})).toEqual({ status: ["Required."] });
  });

  it("read dates written yyyy-mm-dd within the supported range", () => {
    const schema = object({ day: date() });
    expect(parse(schema, { day: "2026-03-16" })).toEqual({ day: "2026-03-16" });
    expect(errorsOf(schema, { day: "2026-02-30" })).toEqual({ day: ["Must be a date in the form yyyy-mm-dd."] });
    expect(errorsOf(schema, { day: "16/03/2026" })).toEqual({ day: ["Must be a date in the form yyyy-mm-dd."] });
    expect(errorsOf(schema, { day: "1999-12-31" })).toEqual({ day: ["Must be between 2000-01-01 and 2100-12-31."] });
  });

  it("can leave out a date, which then means none", () => {
    const schema = object({ validTo: optionalDate() });
    expect(parse(schema, { validTo: null })).toEqual({ validTo: null });
    expect(parse(schema, { validTo: "2026-12-31" })).toEqual({ validTo: "2026-12-31" });
    expect(errorsOf(schema, { validTo: "2026-13-01" })).toEqual({ validTo: ["Must be a date in the form yyyy-mm-dd."] });
  });

  it("report a range that ends before it starts on the end field", () => {
    const schema = object({ from: date(), to: date() }).superRefine((value, ctx) => checkDateRange(value.from, value.to, ctx, "to", "from"));
    expect(errorsOf(schema, { from: "2026-03-10", to: "2026-03-01" })).toEqual({ to: ["Must be on or after from."] });
    expect(errorsOf(schema, { from: "2026-03-10", to: "2026-03-10" })).toEqual({});
  });
});

describe("lists and nested fields", () => {
  const schema = object({
    splits: list(object({ reference: text(20), sharePercent: number({ min: 0 }) }), { max: 2, min: 1, minMessage: "Add at least one rep." }),
  });

  it("name nested fields by position", () => {
    expect(errorsOf(schema, { splits: [{ reference: "R-001", sharePercent: 1 }, { sharePercent: -1 }] })).toEqual({
      "splits[1].reference": ["Required."],
      "splits[1].sharePercent": ["Must be greater than 0."],
    });
  });

  it("report a missing entry as required", () => {
    expect(errorsOf(schema, { splits: [null] })).toEqual({ "splits[0]": ["Required."] });
  });

  it("have a size", () => {
    expect(errorsOf(schema, { splits: [] })).toEqual({ splits: ["Add at least one rep."] });
    const three = Array.from({ length: 3 }, () => ({ reference: "R-001", sharePercent: 1 }));
    expect(errorsOf(schema, { splits: three })).toEqual({ splits: ["Can have at most 2 items."] });
  });

  it("are written as paths", () => {
    expect(fieldName(["lines", 0, "amount"])).toBe("lines[0].amount");
    expect(fieldName([])).toBe("body");
  });

  it("report a body that is not an object", () => {
    expect(errorsOf(schema, [1, 2])).toEqual({ body: ["Must be an object."] });
  });
});

describe("query values", () => {
  const schema = z.object({
    search: query.text(10),
    status: query.oneOf(["Draft", "Active"]),
    memberId: query.id(),
    hasOwedPoints: query.boolean(),
    from: query.date(),
    ...pagingShape,
  });

  it("are optional, with blanks ignored", () => {
    expect(parse(schema, { search: " ", status: "" })).toEqual({});
  });

  it("are converted from text", () => {
    expect(parse(schema, { search: " gift ", status: "active", memberId: "4", hasOwedPoints: "TRUE", from: "2026-03-01", page: "2", pageSize: "50" })).toEqual({
      search: "gift",
      status: "Active",
      memberId: 4,
      hasOwedPoints: true,
      from: "2026-03-01",
      page: 2,
      pageSize: 50,
    });
  });

  it("keep the last of a repeated value", () => {
    expect(parse(schema, { status: ["Draft", "Active"] })).toEqual({ status: "Active" });
  });

  it("report values that cannot be read", () => {
    expect(errorsOf(schema, { status: "Archived", memberId: "x", hasOwedPoints: "maybe", from: "2026-13-01" })).toEqual({
      status: ["Must be one of: Draft, Active."],
      memberId: ["Must be a number."],
      hasOwedPoints: ["Must be true or false."],
      from: ["Must be a date in the form yyyy-mm-dd."],
    });
  });

  it("bound the paging", () => {
    expect(errorsOf(schema, { page: "0", pageSize: "101" })).toEqual({
      page: ["Must be between 1 and 100000."],
      pageSize: ["Must be between 1 and 100."],
    });
    expect(errorsOf(schema, { memberId: "0" })).toEqual({ memberId: ["Must be a positive number."] });
  });
});

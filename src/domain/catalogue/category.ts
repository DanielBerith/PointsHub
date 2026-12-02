import { AggregateRoot } from "../common/entity.js";
import { Guard } from "../common/guard.js";

export interface CategoryState {
  id: number;
  version: number;
  code: string;
  name: string;
}

export class Category extends AggregateRoot {
  static readonly CodeMaxLength = 20;
  static readonly NameMaxLength = 100;

  readonly code: string;
  #name: string;

  private constructor(state: CategoryState) {
    super(state.id, state.version);
    this.code = state.code;
    this.#name = state.name;
  }

  static create(code: string, name: string): Category {
    return new Category({
      id: 0,
      version: 0,
      code: Guard.code(code, "Code", Category.CodeMaxLength),
      name: Guard.text(name, "Name", Category.NameMaxLength),
    });
  }

  static restore(state: CategoryState): Category {
    return new Category(state);
  }

  get name(): string {
    return this.#name;
  }

  rename(name: string): void {
    this.#name = Guard.text(name, "Name", Category.NameMaxLength);
  }
}

import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { afterEach, expect, it } from "vitest";
import { isSubmitKey, moveFocusWithKey } from "./keyboard";

afterEach(cleanup);

it("accepts intentional submit combinations and rejects composition, repeats and extra modifiers", () => {
  expect(isSubmitKey({ key: "Enter", ctrlKey: true })).toBe(true);
  expect(isSubmitKey({ key: "Enter", metaKey: true })).toBe(true);
  for (const extra of [{ isComposing: true }, { nativeEvent: { isComposing: true } }, { keyCode: 229 }, { repeat: true }, { shiftKey: true }, { altKey: true }]) {
    expect(isSubmitKey({ key: "Enter", ctrlKey: true, ...extra })).toBe(false);
  }
  expect(Boolean(isSubmitKey({ key: "Enter" }))).toBe(false);
});

it("moves through contacts using arrow keys, Home and End without activating a contact", () => {
  render(<div onKeyDown={(event) => moveFocusWithKey(event, "button")}>
    <button>Ada</button><button disabled>Unavailable</button><button>Sam</button><button>Riley</button>
  </div>);
  const ada = screen.getByText("Ada"); const sam = screen.getByText("Sam"); const riley = screen.getByText("Riley");
  ada.focus();
  expect(fireEvent.keyDown(ada, { key: "ArrowDown" })).toBe(false);
  expect(document.activeElement).toBe(sam);
  fireEvent.keyDown(sam, { key: "End" });
  expect(document.activeElement).toBe(riley);
  fireEvent.keyDown(riley, { key: "ArrowUp" });
  expect(document.activeElement).toBe(sam);
  fireEvent.keyDown(sam, { key: "Home" });
  expect(document.activeElement).toBe(ada);
  fireEvent.keyDown(ada, { key: "ArrowUp" });
  expect(document.activeElement).toBe(ada);
  expect(fireEvent.keyDown(ada, { key: "Enter" })).toBe(true);
  expect(fireEvent.keyDown(ada, { key: "ArrowDown", ctrlKey: true })).toBe(true);
});

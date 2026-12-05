import { useRef, useState } from "react";
import { cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { afterEach, expect, it } from "vitest";
import EmojiPicker, { insertEmoji } from "./EmojiPicker";

afterEach(cleanup);

it("replaces selected text and never truncates an emoji at the character limit", () => {
  expect(insertEmoji("hello world", "🦋", 6, 11, 20)).toBe("hello 🦋");
  expect(insertEmoji("abc", "🦋", 3, 3, 4)).toBe("abc");
  expect(insertEmoji("abc", "❤️", 1, 2, 4)).toBe("a❤️c");
});

it("moves from search into emoji choices and navigates the six-column grid with keystrokes", () => {
  function Composer() {
    const [value, setValue] = useState("");
    const ref = useRef(null);
    return <><input aria-label="Draft" ref={ref} value={value} readOnly /><EmojiPicker value={value} onChange={setValue} inputRef={ref} /></>;
  }
  render(<Composer />);
  fireEvent.click(screen.getByLabelText("Add emoji"));
  fireEvent.keyDown(screen.getByLabelText("Search emoji"), { key: "ArrowDown" });
  const emojis = [...document.querySelectorAll(".emojiGrid button")];
  expect(document.activeElement).toBe(emojis[0]);
  fireEvent.keyDown(emojis[0], { key: "ArrowRight" });
  expect(document.activeElement).toBe(emojis[1]);
  fireEvent.keyDown(emojis[1], { key: "ArrowDown" });
  expect(document.activeElement).toBe(emojis[7]);
  fireEvent.keyDown(emojis[7], { key: "ArrowUp" });
  expect(document.activeElement).toBe(emojis[1]);
  fireEvent.keyDown(emojis[1], { key: "End" });
  expect(document.activeElement).toBe(emojis.at(-1));
  fireEvent.keyDown(emojis.at(-1), { key: "Home" });
  expect(document.activeElement).toBe(emojis[0]);
});

it("searches emoji and inserts at the saved caret", async () => {
  function Composer() {
    const [value, setValue] = useState("hello world");
    const ref = useRef(null);
    return <><input aria-label="Draft" ref={ref} value={value} onChange={(event) => setValue(event.target.value)} /><EmojiPicker value={value} onChange={setValue} inputRef={ref} /></>;
  }
  render(<Composer />);
  const draft = screen.getByLabelText("Draft");
  draft.focus(); draft.setSelectionRange(6, 11);
  fireEvent.click(screen.getByLabelText("Add emoji"));
  fireEvent.change(screen.getByLabelText("Search emoji"), { target: { value: "butterfly" } });
  fireEvent.click(screen.getByRole("button", { name: "butterfly" }));
  expect(draft.value).toBe("hello 🦋");
  await waitFor(() => expect(document.activeElement).toBe(draft));
  expect(draft.selectionStart).toBe(8);
});

import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { MemoryRouter, useLocation } from "react-router-dom";
import { afterEach, expect, it, vi } from "vitest";
import KeyboardControls from "./KeyboardControls";

afterEach(cleanup);

it("navigates and opens creation without intercepting typing or modified keys", () => {
  const create = vi.fn(); const search = vi.fn();
  function Location() { return <output>{useLocation().pathname}</output>; }
  render(<MemoryRouter><KeyboardControls onCreate={create} onSearch={search} /><Location /><input aria-label="Draft" /><div contentEditable aria-label="Editor" /></MemoryRouter>);
  fireEvent.keyDown(document, { key: "m" });
  expect(screen.getByRole("status").textContent).toBe("/chat");
  fireEvent.keyDown(document, { key: "n" });
  expect(create).toHaveBeenCalledTimes(1);
  fireEvent.keyDown(document, { key: "/" });
  expect(search).toHaveBeenCalledTimes(1);
  fireEvent.keyDown(screen.getByLabelText("Draft"), { key: "n" });
  fireEvent.keyDown(screen.getByLabelText("Editor"), { key: "n" });
  fireEvent.keyDown(document, { key: "n", ctrlKey: true });
  fireEvent.keyDown(document, { key: "n", isComposing: true });
  expect(create).toHaveBeenCalledTimes(1);
  fireEvent.keyDown(document, { key: "?", shiftKey: true });
  expect(screen.getByRole("dialog", { name: "Keyboard shortcuts" })).toBeTruthy();
  fireEvent.keyDown(document, { key: "n" });
  expect(create).toHaveBeenCalledTimes(1);
});

it("moves focus through feed posts and activates actions only on the focused post", () => {
  const like = vi.fn(); const share = vi.fn(); const comment = vi.fn();
  render(<MemoryRouter><KeyboardControls onCreate={() => {}} onSearch={() => {}} />
    <article className="postCard" tabIndex={0} aria-label="First"><button aria-label="Like" onClick={like} /></article>
    <article className="postCard" tabIndex={0} aria-label="Second"><button aria-label="Share" onClick={share} /><button aria-label="Comment" onClick={comment} /></article>
  </MemoryRouter>);
  fireEvent.keyDown(document, { key: "j" });
  expect(document.activeElement).toBe(screen.getByLabelText("First"));
  fireEvent.keyDown(document, { key: "l" });
  expect(like).toHaveBeenCalledTimes(1);
  fireEvent.keyDown(document, { key: "j" });
  expect(document.activeElement).toBe(screen.getByLabelText("Second"));
  fireEvent.keyDown(document, { key: "s" });
  fireEvent.keyDown(document, { key: "c" });
  expect(share).toHaveBeenCalledTimes(1);
  expect(comment).toHaveBeenCalledTimes(1);
  fireEvent.keyDown(document, { key: "k" });
  expect(document.activeElement).toBe(screen.getByLabelText("First"));
});

it("opens search with Ctrl/Cmd+K from a text field and preserves other browser shortcuts", () => {
  const search = vi.fn();
  render(<MemoryRouter><KeyboardControls onCreate={() => {}} onSearch={search} /><input aria-label="Draft" /></MemoryRouter>);
  const draft = screen.getByLabelText("Draft");
  expect(fireEvent.keyDown(draft, { key: "k", ctrlKey: true })).toBe(false);
  expect(fireEvent.keyDown(draft, { key: "k", metaKey: true })).toBe(false);
  expect(search).toHaveBeenCalledTimes(2);
  expect(fireEvent.keyDown(draft, { key: "k" })).toBe(true);
  expect(fireEvent.keyDown(document, { key: "w", ctrlKey: true })).toBe(true);
  fireEvent.keyDown(draft, { key: "k", ctrlKey: true, isComposing: true });
  fireEvent.keyDown(draft, { key: "k", ctrlKey: true, repeat: true });
  expect(search).toHaveBeenCalledTimes(2);
});

it("acts on a visible post before it has been focused", () => {
  const like = vi.fn();
  render(<MemoryRouter><KeyboardControls onCreate={() => {}} onSearch={() => {}} />
    <article className="postCard" tabIndex={0} aria-label="Visible post"><button aria-label="Like" onClick={like} /></article>
  </MemoryRouter>);
  const card = screen.getByLabelText("Visible post");
  card.getBoundingClientRect = () => ({ top: 120, bottom: 620 });
  fireEvent.keyDown(document, { key: "l" });
  expect(like).toHaveBeenCalledTimes(1);
  expect(document.activeElement).toBe(card);
});

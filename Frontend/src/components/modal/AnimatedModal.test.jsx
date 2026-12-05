import { useState } from "react";
import { cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { afterEach, expect, it } from "vitest";
import AnimatedModal from "./AnimatedModal";

afterEach(cleanup);

it("traps focus and Escape closes only the top dialog, then restores focus", async () => {
  function Modals() {
    const [parent, setParent] = useState(false);
    const [child, setChild] = useState(false);
    return <><button onClick={() => setParent(true)}>Open</button>{parent && <AnimatedModal label="Parent" onClose={() => setParent(false)}><button onClick={() => setChild(true)}>Open child</button>{child && <AnimatedModal label="Child" onClose={() => setChild(false)}><button>Last</button></AnimatedModal>}</AnimatedModal>}</>;
  }
  render(<Modals />);
  const opener = screen.getByText("Open"); opener.focus(); fireEvent.click(opener);
  const childOpener = screen.getByText("Open child"); childOpener.focus(); fireEvent.click(childOpener);
  const last = screen.getByText("Last"); last.focus();
  fireEvent.keyDown(document, { key: "Tab" });
  expect(document.activeElement).toBe(screen.getByRole("dialog", { name: "Child" }).parentElement.querySelector('[aria-label="Close"]'));
  fireEvent.keyDown(document, { key: "Escape" });
  await waitFor(() => expect(screen.queryByRole("dialog", { name: "Child" })).toBeNull());
  expect(screen.getByRole("dialog", { name: "Parent" })).toBeTruthy();
  expect(document.activeElement).toBe(childOpener);
  fireEvent.keyDown(document, { key: "Escape" });
  await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
  expect(document.activeElement).toBe(opener);
});

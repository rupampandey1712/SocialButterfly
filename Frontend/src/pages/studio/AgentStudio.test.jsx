import { cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import AgentStudio from "./AgentStudio";
import { fetchAgentWorkflows, runAgentWorkflow } from "../../utils/agents";

vi.mock("../../utils/agents", () => ({ fetchAgentWorkflows: vi.fn(), runAgentWorkflow: vi.fn() }));
vi.mock("../../components/createPost/CreatePostModal", () => ({
  default: ({ initialCaption }) => <div role="dialog">{initialCaption}</div>,
}));

beforeEach(() => fetchAgentWorkflows.mockResolvedValue({ configured: true }));
afterEach(cleanup);

async function ready() {
  render(<AgentStudio />);
  fireEvent.change(screen.getByLabelText("Your brief"), { target: { value: "Garden opening" } });
  await waitFor(() => expect(screen.getByRole("button", { name: "Prepare draft" }).disabled).toBe(false));
}

describe("Writing workspace", () => {
  it("runs the selected workflow and transfers an edited draft only after the user opens the composer", async () => {
    runAgentWorkflow.mockResolvedValue({ text: "Initial draft", steps: [{ agent: "Reviewer", text: "Check the date." }] });
    await ready();
    fireEvent.change(screen.getByLabelText("What would you like to do?"), { target: { value: "repurpose-post" } });
    expect(screen.getByRole("button", { name: "Prepare draft" }).disabled).toBe(true);
    fireEvent.change(screen.getByLabelText("Original text"), { target: { value: "Garden opens Sunday" } });
    fireEvent.click(screen.getByRole("button", { name: "Prepare draft" }));
    const draft = await screen.findByLabelText("Your draft");
    expect(runAgentWorkflow.mock.calls[0][0]).toEqual({ workflow: "repurpose-post", brief: "Garden opening", sourceText: "Garden opens Sunday", audience: "", tone: "friendly" });
    expect(screen.queryByRole("dialog")).toBeNull();
    fireEvent.change(draft, { target: { value: "My edited caption" } });
    fireEvent.click(screen.getByRole("button", { name: "Open in post composer" }));
    expect(screen.getByRole("dialog").textContent).toBe("My edited caption");
  });

  it("lists the verifier's suggestions with the draft", async () => {
    runAgentWorkflow.mockResolvedValue({ text: "Draft", steps: [], warnings: ["This draft has 5 hashtags. We suggest keeping it to 3 or fewer."] });
    await ready();
    fireEvent.click(screen.getByRole("button", { name: "Prepare draft" }));
    const list = await screen.findByRole("list", { name: "Suggestions for this draft" });
    expect(list.textContent).toContain("5 hashtags");
  });

  it("aborts a cancelled run and ignores a late response", async () => {
    let resolve;
    runAgentWorkflow.mockImplementation(() => new Promise((done) => { resolve = done; }));
    await ready();
    fireEvent.click(screen.getByRole("button", { name: "Prepare draft" }));
    const signal = runAgentWorkflow.mock.calls[0][1];
    fireEvent.click(screen.getByRole("button", { name: "Cancel" }));
    expect(signal.aborted).toBe(true);
    resolve({ text: "Late draft", steps: [] });
    await waitFor(() => expect(screen.getByRole("button", { name: "Prepare draft" }).disabled).toBe(false));
    expect(screen.queryByLabelText("Your draft")).toBeNull();
  });

  it("shows provider errors and allows retry", async () => {
    runAgentWorkflow.mockRejectedValue({ response: { data: { title: "Text generation timed out." } } });
    await ready();
    fireEvent.click(screen.getByRole("button", { name: "Prepare draft" }));
    expect((await screen.findByRole("alert")).textContent).toContain("Text generation timed out.");
    expect(screen.getByRole("button", { name: "Prepare draft" }).disabled).toBe(false);
  });

  it("disables generation when the provider is unconfigured", async () => {
    fetchAgentWorkflows.mockResolvedValue({ configured: false });
    render(<AgentStudio />);
    await screen.findByText("Writing assistants aren't available yet.");
    expect(screen.getByRole("button", { name: "Prepare draft" }).disabled).toBe(true);
    expect(runAgentWorkflow).not.toHaveBeenCalled();
  });
});

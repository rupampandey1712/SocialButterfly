import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { MemoryRouter, Routes, Route } from "react-router-dom";
import { afterEach, beforeEach, expect, it, vi } from "vitest";
import axios from "axios";
import AdminGate from "./AdminGate";
import { startSession, clearSession } from "../utils/session";
vi.mock("axios", () => ({ default: { get: vi.fn() } }));
vi.mock("../utils/session", () => ({ startSession: vi.fn(), clearSession: vi.fn() }));
vi.mock("../utils/api", () => ({ getApiUrl: (path) => path }));
vi.mock("./AdminMfaSetup", () => ({ default: ({ onContinue }) => <div><p>Admin setup required</p><button onClick={onContinue}>Continue</button></div> }));
afterEach(cleanup);
beforeEach(() => { vi.clearAllMocks(); });
function visit() { render(<MemoryRouter initialEntries={["/tables"]}><Routes><Route path="/tables" element={<AdminGate><h1>Private administration</h1></AdminGate>} /><Route path="/login" element={<h1>Sign in</h1>} /><Route path="/" element={<h1>Your feed</h1>} /></Routes></MemoryRouter>); }
it("blocks a direct URL visit with forged cached admin information", async () => {
  axios.get.mockResolvedValue({ data: { authenticated: true, role: "User" } });
  visit(); await screen.findByText("Your feed"); expect(screen.queryByText("Private administration")).toBeNull();
  expect(startSession).toHaveBeenCalledWith({ authenticated: true, role: "User" });
});
it("requires a server-confirmed administrator", async () => {
  axios.get.mockResolvedValue({ data: { authenticated: true, role: "Admin" } });
  visit(); await screen.findByText("Private administration");
});
it("shows two-factor setup instead of admin tools until the administrator turns it on", async () => {
  axios.get.mockResolvedValueOnce({ data: { authenticated: true, role: "Admin", adminMfaRequired: true } })
    .mockResolvedValueOnce({ data: { authenticated: true, role: "Admin", adminMfaRequired: false } });
  visit();
  await screen.findByText("Admin setup required");
  expect(screen.queryByText("Private administration")).toBeNull();
  fireEvent.click(screen.getByRole("button", { name: "Continue" }));
  await screen.findByText("Private administration");
});
it("sends an anonymous direct URL visit to sign in", async () => {
  axios.get.mockResolvedValue({ data: { authenticated: false } });
  visit(); await screen.findByText("Sign in"); expect(clearSession).toHaveBeenCalled();
});
it("fails closed when account access cannot be checked", async () => {
  axios.get.mockRejectedValue(new Error("offline")); visit(); await screen.findByRole("alert");
  expect(screen.queryByText("Private administration")).toBeNull();
});

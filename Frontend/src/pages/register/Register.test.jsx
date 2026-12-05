import { cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";
import { afterEach, beforeEach, expect, it, vi } from "vitest";
import Register from "./Register";
import { checkAvailability, register, confirmCode, login, sendCode } from "../../utils/account";
import { startSession } from "../../utils/session";

vi.mock("../auth/AuthShell", () => ({ default: ({ children }) => <>{children}</> }));
vi.mock("../../utils/session", () => ({ startSession: vi.fn(), updateSessionProfile: vi.fn() }));
vi.mock("../../utils/account", async () => ({ ...await vi.importActual("../../utils/account"), checkAvailability: vi.fn(), register: vi.fn(), confirmCode: vi.fn(), login: vi.fn(), sendCode: vi.fn() }));
afterEach(cleanup);
beforeEach(() => {
  checkAvailability.mockResolvedValue({ emailAvailable: true, usernameAvailable: true });
  register.mockResolvedValue({ id: 3, username: "new.person", verificationTarget: "new@test.com", verification: { channel: "Email", destination: "n***@test.com" } });
  confirmCode.mockResolvedValue({ verified: true });
  login.mockResolvedValue({ id: 3, username: "new.person" });
});

async function createAccount() {
  render(<MemoryRouter><Register /></MemoryRouter>);
  fireEvent.change(screen.getByLabelText("Email address"), { target: { value: "new@test.com" } });
  fireEvent.change(screen.getByLabelText("Username"), { target: { value: "new.person" } });
  fireEvent.change(screen.getByLabelText("Full name"), { target: { value: "New Person" } });
  fireEvent.change(screen.getByLabelText("Password"), { target: { value: "Password123" } });
  fireEvent.change(screen.getByLabelText("Birthday"), { target: { value: "2000-01-01" } });
  fireEvent.click(screen.getByLabelText(/I accept the/));
  fireEvent.click(screen.getByLabelText(/I have read the/));
  const submit = screen.getByRole("button", { name: "Sign up" });
  await waitFor(() => expect(submit.disabled).toBe(false), { timeout: 3000 });
  fireEvent.click(submit);
  await screen.findByRole("heading", { name: "Confirm your email" });
}

it("requires email and stays out of the app until the mailed code is confirmed", async () => {
  await createAccount();
  expect(register).toHaveBeenCalledWith(expect.objectContaining({ Email: "new@test.com" }));
  expect(sendCode).not.toHaveBeenCalled(); // Registration already sent the message.
  expect(startSession).not.toHaveBeenCalled();
  expect(login).not.toHaveBeenCalled();
  expect(screen.queryByText("Dev mode")).toBeNull();
  fireEvent.change(screen.getByLabelText("Digit 1"), { target: { value: "123456" } });
  await screen.findByRole("heading", { name: "Add a profile photo" });
  expect(confirmCode).toHaveBeenCalledWith("new@test.com", "Verify", "123456");
  expect(startSession).toHaveBeenCalledWith(expect.objectContaining({ id: 3 }));
});

it("keeps access blocked after a wrong code and lets the user retry", async () => {
  confirmCode.mockRejectedValueOnce({ response: { data: "That code isn't valid." } }).mockResolvedValue({ verified: true });
  await createAccount();
  fireEvent.change(screen.getByLabelText("Digit 1"), { target: { value: "000000" } });
  await screen.findByRole("alert");
  expect(startSession).not.toHaveBeenCalled();
  expect(login).not.toHaveBeenCalled();
  fireEvent.change(screen.getByLabelText("Digit 1"), { target: { value: "123456" } });
  await screen.findByRole("heading", { name: "Add a profile photo" });
});

it("does not request minor account availability before a guardian permission code", async () => {
  checkAvailability.mockClear();
  render(<MemoryRouter><Register /></MemoryRouter>);
  const minorBirthday = new Date(); minorBirthday.setFullYear(minorBirthday.getFullYear() - 15);
  fireEvent.change(screen.getByLabelText("Birthday"), { target: { value: minorBirthday.toISOString().slice(0, 10) } });
  expect(screen.getByLabelText("Email address").closest("fieldset").disabled).toBe(true);
  expect(screen.getByRole("link", { name: "Guardian consent" })).toBeTruthy();
  expect(screen.getByRole("button", { name: "Sign up" }).disabled).toBe(true);
  expect(checkAvailability).not.toHaveBeenCalled();
});

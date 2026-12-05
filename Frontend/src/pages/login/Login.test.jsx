import { cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";
import { afterEach, expect, it, vi } from "vitest";
import Login from "./Login";
import { login, confirmCode } from "../../utils/account";
import { startSession } from "../../utils/session";

vi.mock("../auth/AuthShell", () => ({ default: ({ children }) => <>{children}</> }));
vi.mock("../../utils/session", () => ({ startSession: vi.fn() }));
vi.mock("../../utils/account", async () => ({ ...await vi.importActual("../../utils/account"), login: vi.fn(), confirmCode: vi.fn(), sendCode: vi.fn() }));
afterEach(cleanup);

it("takes an unconfirmed password login to email confirmation without starting a session", async () => {
  login.mockRejectedValue({ response: { status: 403, data: { code: "email_confirmation_required", target: "new@test.com" } } });
  render(<MemoryRouter><Login /></MemoryRouter>);
  fireEvent.change(screen.getByLabelText("Phone number, username, or email"), { target: { value: "new.person" } });
  fireEvent.change(screen.getByLabelText("Password"), { target: { value: "Password123" } });
  fireEvent.click(screen.getByRole("button", { name: "Log in" }));
  await screen.findByRole("heading", { name: "Confirm your email" });
  expect(startSession).not.toHaveBeenCalled();
  expect(screen.getByText("new@test.com")).toBeTruthy();
  confirmCode.mockRejectedValue({ response: { data: "That code isn't valid." } });
  fireEvent.change(screen.getByLabelText("Digit 1"), { target: { value: "000000" } });
  await waitFor(() => expect(confirmCode).toHaveBeenCalledWith("new@test.com", "Login", "000000", undefined, ""));
  await screen.findByRole("alert");
  expect(startSession).not.toHaveBeenCalled();
});

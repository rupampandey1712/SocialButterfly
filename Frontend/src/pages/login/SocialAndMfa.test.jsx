import { cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";
import { afterEach, beforeEach, expect, it, vi } from "vitest";
import Login from "./Login";
import SignInSection from "../settings/SignInSection";
import { login } from "../../utils/account";
import { startSession } from "../../utils/session";
import * as social from "../../utils/social";

vi.mock("../auth/AuthShell", () => ({ default: ({ children }) => <>{children}</> }));
vi.mock("../../utils/session", () => ({ startSession: vi.fn() }));
vi.mock("../../components/toast/Toaster", () => ({ showToast: vi.fn() }));
vi.mock("qrcode", () => ({ default: { toDataURL: vi.fn(async () => "data:image/png;base64,QR") } }));
vi.mock("../../utils/account", async () => ({ ...await vi.importActual("../../utils/account"), login: vi.fn(), confirmCode: vi.fn(), sendCode: vi.fn() }));
vi.mock("../../utils/social", async () => ({
  ...await vi.importActual("../../utils/social"),
  fetchProviders: vi.fn(),
  startSocialSignIn: vi.fn(),
  startSocialLink: vi.fn(),
  verifyMfa: vi.fn(),
  fetchLinkedAccounts: vi.fn(),
  unlinkAccount: vi.fn(),
  fetchMfaStatus: vi.fn(),
  beginMfaSetup: vi.fn(),
  enableMfa: vi.fn(),
}));

const assign = vi.fn();
beforeEach(() => {
  vi.clearAllMocks();
  social.fetchProviders.mockResolvedValue([{ id: "Google", name: "Google" }, { id: "GitHub", name: "GitHub" }]);
  Object.defineProperty(window, "location", { configurable: true, value: { ...window.location, assign } });
});
afterEach(cleanup);

it("shows only the configured providers and starts a full-page social sign-in", async () => {
  render(<MemoryRouter><Login /></MemoryRouter>);
  fireEvent.click(await screen.findByRole("button", { name: "Continue with GitHub" }));
  expect(social.startSocialSignIn).toHaveBeenCalledWith("GitHub", "/");
  expect(screen.getByRole("button", { name: "Continue with Google" }).disabled).toBe(true);
  expect(screen.queryByRole("button", { name: /Facebook|Apple/ })).toBeNull();
});

it("shows no social buttons when no provider is configured", async () => {
  social.fetchProviders.mockResolvedValue([]);
  render(<MemoryRouter><Login /></MemoryRouter>);
  await waitFor(() => expect(social.fetchProviders).toHaveBeenCalled());
  expect(screen.queryByRole("button", { name: /Continue with/ })).toBeNull();
});

it("explains a provider error from the redirect", async () => {
  render(<MemoryRouter initialEntries={["/login?social_error=link_required&provider=Facebook"]}><Login /></MemoryRouter>);
  expect((await screen.findByRole("alert")).textContent).toContain("Log in with your password, then connect Facebook in Settings");
});

it("asks for the second factor after a correct password and only then starts the session", async () => {
  login.mockResolvedValue({ mfaRequired: true });
  social.verifyMfa.mockRejectedValueOnce({ response: { status: 401, data: "That code isn't right." } })
    .mockResolvedValueOnce({ session: { id: 7, username: "ava" }, returnUrl: "/settings" });
  render(<MemoryRouter><Login /></MemoryRouter>);
  fireEvent.change(screen.getByLabelText("Phone number, username, or email"), { target: { value: "ava" } });
  fireEvent.change(screen.getByLabelText("Password"), { target: { value: "Password123" } });
  fireEvent.click(screen.getByRole("button", { name: "Log in" }));

  await screen.findByRole("heading", { name: "Two-factor authentication" });
  expect(startSession).not.toHaveBeenCalled();
  fireEvent.change(screen.getByLabelText("Digit 1"), { target: { value: "000000" } });
  await screen.findByText("That code isn't right.");
  expect(startSession).not.toHaveBeenCalled();

  fireEvent.click(screen.getByRole("button", { name: "Lost your phone? Use a recovery code" }));
  fireEvent.change(screen.getByLabelText("Recovery code"), { target: { value: "abcde-fghjk" } });
  fireEvent.click(screen.getByRole("button", { name: "Verify" }));
  await waitFor(() => expect(startSession).toHaveBeenCalledWith({ id: 7, username: "ava" }));
  expect(social.verifyMfa).toHaveBeenLastCalledWith("abcde-fghjk", "");
  expect(assign).toHaveBeenCalledWith("/settings");
});

it("opens straight on the code step after a social sign-in that needs MFA, and recovers when it expired", async () => {
  social.verifyMfa.mockRejectedValue({ response: { status: 401, data: { code: "mfa_expired", message: "This sign-in expired. Please log in again." } } });
  render(<MemoryRouter initialEntries={["/login?mfa=1"]}><Login /></MemoryRouter>);
  fireEvent.change(await screen.findByLabelText("Digit 1"), { target: { value: "123456" } });
  await screen.findByText("This sign-in expired. Please log in again.");
  fireEvent.click(screen.getByRole("button", { name: "Log in again" }));
  expect(await screen.findByLabelText("Password")).toBeTruthy();
});

it("sets up an authenticator app: QR code, a working code, then recovery codes shown once", async () => {
  social.fetchLinkedAccounts.mockResolvedValue([{ provider: "Google", email: "ava@example.com" }]);
  social.fetchMfaStatus.mockResolvedValueOnce({ enabled: false, recoveryCodesRemaining: 0 })
    .mockResolvedValue({ enabled: true, recoveryCodesRemaining: 10 });
  social.beginMfaSetup.mockResolvedValue({ secret: "JBSWY3DPEHPK3PXP", provisioningUri: "otpauth://totp/x" });
  social.enableMfa.mockResolvedValue(["abcde-fghjk", "mnpqr-stuvw"]);
  render(<MemoryRouter initialEntries={["/settings?tab=signin"]}><SignInSection /></MemoryRouter>);

  expect(await screen.findByText("Connected as ava@example.com")).toBeTruthy();
  fireEvent.click(screen.getByRole("button", { name: "Connect" }));
  expect(social.startSocialLink).toHaveBeenCalledWith("GitHub");

  fireEvent.click(await screen.findByRole("button", { name: "Set up" }));
  expect((await screen.findByAltText(/QR code/)).getAttribute("src")).toBe("data:image/png;base64,QR");
  expect(screen.getByLabelText("Setup key").textContent).toBe("JBSW Y3DP EHPK 3PXP");
  fireEvent.change(screen.getByLabelText("Digit 1"), { target: { value: "123456" } });

  await screen.findByRole("heading", { name: "Save your recovery codes" });
  expect(social.enableMfa).toHaveBeenCalledWith("123456");
  expect(screen.getByText("mnpqr-stuvw")).toBeTruthy();
  fireEvent.click(screen.getByRole("button", { name: "I've saved them" }));
  expect(await screen.findByText(/10 recovery codes left/)).toBeTruthy();
});

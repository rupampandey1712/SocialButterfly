import axios from "axios";
import { getApiUrl } from "./api";

let providersRequest = null;

/** Providers with credentials configured on the server ("Continue with ..." buttons). Cached per page load. */
export function fetchProviders() {
  providersRequest ??= axios.get(getApiUrl("/api/auth/providers"))
    .then((response) => response.data ?? [])
    .catch(() => { providersRequest = null; return []; });
  return providersRequest;
}

/** Full-page navigation: the provider's sign-in page can't run inside an XHR. */
export function startSocialSignIn(provider, returnUrl = "/") {
  const query = returnUrl && returnUrl !== "/" ? `?returnUrl=${encodeURIComponent(returnUrl)}` : "";
  window.location.assign(getApiUrl(`/api/auth/external/${encodeURIComponent(provider)}${query}`));
}

export function startSocialLink(provider) {
  window.location.assign(getApiUrl(`/api/auth/external/${encodeURIComponent(provider)}/link`));
}

export async function fetchPendingSignUp() {
  const response = await axios.get(getApiUrl("/api/auth/external/pending"));
  return response.data;
}

export async function completeSocialSignUp(fields) {
  const response = await axios.post(getApiUrl("/api/auth/external/register"), fields);
  return response.data;
}

export async function fetchLinkedAccounts() {
  const response = await axios.get(getApiUrl("/api/auth/external/links"));
  return response.data ?? [];
}

export async function unlinkAccount(provider) {
  await axios.delete(getApiUrl(`/api/auth/external/${encodeURIComponent(provider)}`));
}

/** Second sign-in step. Returns { session, returnUrl }. */
export async function verifyMfa(code, website = "") {
  const response = await axios.post(getApiUrl("/api/Account/mfa/verify"), { code, website });
  return response.data;
}

export async function fetchMfaStatus() {
  const response = await axios.get(getApiUrl("/api/Account/me/mfa"));
  return response.data;
}

export async function beginMfaSetup() {
  const response = await axios.post(getApiUrl("/api/Account/me/mfa/setup"));
  return response.data;
}

export async function enableMfa(code) {
  const response = await axios.post(getApiUrl("/api/Account/me/mfa/enable"), { code });
  return response.data.recoveryCodes;
}

export async function disableMfa(code) {
  await axios.post(getApiUrl("/api/Account/me/mfa/disable"), { code });
}

export async function regenerateRecoveryCodes(code) {
  const response = await axios.post(getApiUrl("/api/Account/me/mfa/recovery-codes"), { code });
  return response.data.recoveryCodes;
}

/** Messages for the ?social_error= / ?link_error= codes the server redirects with. */
export function socialErrorMessage(code, provider = "that provider") {
  return {
    cancelled: "Sign-in was cancelled.",
    expired: "That sign-in took too long. Please try again.",
    failed: `We couldn't sign you in with ${provider}. Please try again.`,
    link_required: `An account with your ${provider} email already exists. Log in with your password, then connect ${provider} in Settings.`,
    confirm_email: "Confirm your email first: use \"Log in with a one-time code\" with your email address.",
    unavailable: "This account can't be used right now.",
    linked_elsewhere: `That ${provider} account is already connected to a different SocialButterfly account.`,
    provider_already_linked: `A different ${provider} account is already connected. Disconnect it first.`,
  }[code] ?? (code ? "Something went wrong. Please try again." : "");
}

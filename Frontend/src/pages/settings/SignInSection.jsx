import { useEffect, useState } from "react";
import { useSearchParams } from "react-router-dom";
import QRCode from "qrcode";
import { Apple, CheckCircleRounded, Facebook, GitHub, Google, PhonelinkLockRounded } from "@mui/icons-material";
import { showToast } from "../../components/toast/Toaster";
import { OtpInput } from "../auth/AuthFields";
import { apiError } from "../../utils/account";
import {
  beginMfaSetup,
  disableMfa,
  enableMfa,
  fetchLinkedAccounts,
  fetchMfaStatus,
  fetchProviders,
  regenerateRecoveryCodes,
  socialErrorMessage,
  startSocialLink,
  unlinkAccount,
} from "../../utils/social";

const icons = { Google: <Google />, GitHub: <GitHub />, Facebook: <Facebook />, Apple: <Apple /> };

/** Settings → Sign-in & 2FA: connected social accounts and authenticator-app MFA. */
export default function SignInSection() {
  return (
    <div className="settingsSection">
      <h2>Sign-in & 2FA</h2>
      <p className="settingsLead">Choose how you log in, and add a second step so a stolen password isn't enough.</p>
      <TwoFactorCard />
      <ConnectedAccountsCard />
    </div>
  );
}

function ConnectedAccountsCard() {
  const [params, setParams] = useSearchParams();
  const [providers, setProviders] = useState(null);
  const [links, setLinks] = useState([]);
  const [confirming, setConfirming] = useState(null);
  const [busy, setBusy] = useState(null);

  const load = () => Promise.all([fetchProviders(), fetchLinkedAccounts()])
    .then(([available, linked]) => { setProviders(available); setLinks(linked); })
    .catch(() => setProviders([]));

  useEffect(() => {
    load();
    // Back from the provider: /settings?tab=signin&linked=Google or &link_error=...
    const linked = params.get("linked");
    const linkError = params.get("link_error");
    if (linked) showToast(`${linked} connected`);
    if (linkError) showToast(socialErrorMessage(linkError, params.get("provider") || undefined));
    if (linked || linkError) setParams({ tab: "signin" }, { replace: true });
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  const disconnect = async (provider) => {
    setBusy(provider);
    try {
      await unlinkAccount(provider);
      showToast(`${provider} disconnected`);
      setConfirming(null);
      await load();
    } catch (err) {
      showToast(apiError(err, `Couldn't disconnect ${provider}.`));
    } finally {
      setBusy(null);
    }
  };

  if (providers === null) return <div className="settingsCard"><div className="igSpinner" /></div>;
  // Hide the card entirely until at least one provider is configured on the server.
  if (providers.length === 0 && links.length === 0) return null;
  const rows = [...providers.map((p) => p.id), ...links.map((l) => l.provider).filter((id) => !providers.some((p) => p.id === id))];

  return (
    <div className="settingsCard">
      <h3>Connected accounts</h3>
      <p className="settingsLead">Log in with one click. We only use these to confirm it's you; we never post anything.</p>
      <ul className="settingsLinkList">
        {rows.map((id) => {
          const link = links.find((l) => l.provider === id);
          return (
            <li key={id} className="settingsLinkRow">
              <span className="settingsLinkIcon" aria-hidden="true">{icons[id]}</span>
              <span className="settingsLinkText">
                <strong>{id}</strong>
                <small>{link ? `Connected${link.email ? ` as ${link.email}` : ""}` : "Not connected"}</small>
              </span>
              {link ? (
                confirming === id ? (
                  <span className="settingsLinkActions">
                    <button type="button" className="igButton secondary" onClick={() => setConfirming(null)}>Keep</button>
                    <button type="button" className="igButton danger" disabled={busy === id} onClick={() => disconnect(id)}>Disconnect</button>
                  </span>
                ) : (
                  <button type="button" className="igButton secondary" onClick={() => setConfirming(id)}>Disconnect</button>
                )
              ) : providers.some((p) => p.id === id) ? (
                <button type="button" className="igButton" onClick={() => startSocialLink(id)}>Connect</button>
              ) : null}
            </li>
          );
        })}
      </ul>
    </div>
  );
}

export function TwoFactorCard() {
  const [status, setStatus] = useState(null);
  const [setup, setSetup] = useState(null); // { secret, provisioningUri, qr }
  const [recoveryCodes, setRecoveryCodes] = useState(null);
  const [action, setAction] = useState(null); // "disable" | "regenerate"
  const [code, setCode] = useState("");
  const [isBusy, setIsBusy] = useState(false);
  const [error, setError] = useState("");

  const refresh = () => fetchMfaStatus().then(setStatus).catch(() => setStatus({ enabled: false, recoveryCodesRemaining: 0 }));
  useEffect(() => { refresh(); }, []);

  const start = async () => {
    setIsBusy(true);
    setError("");
    try {
      const data = await beginMfaSetup();
      const qr = await QRCode.toDataURL(data.provisioningUri, { margin: 1, width: 200, errorCorrectionLevel: "M" });
      setSetup({ ...data, qr });
      setCode("");
    } catch (err) {
      setError(apiError(err, "Couldn't start two-factor setup."));
    } finally {
      setIsBusy(false);
    }
  };

  const confirmSetup = async (value = code) => {
    if (value.length !== 6 || isBusy) return;
    setIsBusy(true);
    setError("");
    try {
      setRecoveryCodes(await enableMfa(value));
      setSetup(null);
      setCode("");
      await refresh();
      showToast("Two-factor authentication is on");
    } catch (err) {
      setError(apiError(err, "That code isn't right."));
    } finally {
      setIsBusy(false);
    }
  };

  const runAction = async (event) => {
    event.preventDefault();
    if (!code.trim() || isBusy) return;
    setIsBusy(true);
    setError("");
    try {
      if (action === "disable") {
        await disableMfa(code.trim());
        showToast("Two-factor authentication is off");
      } else {
        setRecoveryCodes(await regenerateRecoveryCodes(code.trim()));
      }
      setAction(null);
      setCode("");
      await refresh();
    } catch (err) {
      setError(apiError(err, "That code isn't right."));
    } finally {
      setIsBusy(false);
    }
  };

  if (!status) return <div className="settingsCard"><div className="igSpinner" /></div>;

  if (recoveryCodes) {
    const text = `SocialButterfly recovery codes\nEach code works once.\n\n${recoveryCodes.join("\n")}\n`;
    return (
      <div className="settingsCard">
        <h3>Save your recovery codes</h3>
        <p className="settingsLead">If you lose your phone, each of these codes lets you log in once. Store them somewhere safe; they won't be shown again.</p>
        <ol className="settingsRecoveryCodes">{recoveryCodes.map((c) => <li key={c}><code>{c}</code></li>)}</ol>
        <div className="settingsLinkActions">
          <button type="button" className="igButton secondary" onClick={() => navigator.clipboard?.writeText(text).then(() => showToast("Copied"), () => showToast("Couldn't copy"))}>Copy</button>
          <button type="button" className="igButton secondary" onClick={() => {
            const url = URL.createObjectURL(new Blob([text], { type: "text/plain" }));
            const link = document.createElement("a");
            link.href = url; link.download = "socialbutterfly-recovery-codes.txt"; link.click();
            setTimeout(() => URL.revokeObjectURL(url), 30000);
          }}>Download</button>
          <button type="button" className="igButton" onClick={() => setRecoveryCodes(null)}>I've saved them</button>
        </div>
      </div>
    );
  }

  if (setup) {
    return (
      <div className="settingsCard">
        <h3>Set up your authenticator app</h3>
        <ol className="settingsSteps">
          <li>Open an authenticator app (Google Authenticator, Microsoft Authenticator, 1Password, Authy…).</li>
          <li>Scan this QR code, or enter the key by hand.</li>
        </ol>
        <div className="settingsQr">
          <img src={setup.qr} alt="QR code to add SocialButterfly to your authenticator app" width="200" height="200" />
          <code className="settingsSecret" aria-label="Setup key">{setup.secret.match(/.{1,4}/g).join(" ")}</code>
        </div>
        <p className="settingsLead">3. Enter the 6-digit code the app shows:</p>
        <OtpInput value={code} onChange={setCode} onComplete={confirmSetup} disabled={isBusy} hasError={Boolean(error)} />
        {error && <p className="settingsError" role="alert">{error}</p>}
        <div className="settingsLinkActions">
          <button type="button" className="igButton secondary" onClick={() => { setSetup(null); setError(""); }}>Cancel</button>
          <button type="button" className="igButton" disabled={code.length !== 6 || isBusy} onClick={() => confirmSetup()}>Turn on</button>
        </div>
      </div>
    );
  }

  return (
    <div className="settingsCard">
      <h3><PhonelinkLockRounded fontSize="small" /> Two-factor authentication</h3>
      {status.enabled ? (
        <>
          <p className="settingsLead">
            <span className="settingsBadge isVerified"><CheckCircleRounded fontSize="small" /> On</span>{" "}
            Every login also asks for a code from your app. {status.recoveryCodesRemaining} recovery code{status.recoveryCodesRemaining === 1 ? "" : "s"} left.
          </p>
          {action ? (
            <form onSubmit={runAction} className="settingsInlineForm">
              <label className="settingsField">
                <span>{action === "disable" ? "To turn it off, enter" : "To make new codes, enter"} an authenticator or recovery code</span>
                <input value={code} onChange={(e) => setCode(e.target.value)} autoComplete="one-time-code" maxLength={20} autoFocus />
              </label>
              {error && <p className="settingsError" role="alert">{error}</p>}
              <div className="settingsLinkActions">
                <button type="button" className="igButton secondary" onClick={() => { setAction(null); setCode(""); setError(""); }}>Cancel</button>
                <button type="submit" className={`igButton ${action === "disable" ? "danger" : ""}`} disabled={!code.trim() || isBusy}>
                  {action === "disable" ? "Turn off" : "Make new codes"}
                </button>
              </div>
            </form>
          ) : (
            <div className="settingsLinkActions">
              <button type="button" className="igButton secondary" onClick={() => setAction("regenerate")}>New recovery codes</button>
              <button type="button" className="igButton secondary" onClick={() => setAction("disable")}>Turn off</button>
            </div>
          )}
        </>
      ) : (
        <>
          <p className="settingsLead">Protect your account with a code from an authenticator app. It applies to every way you log in, including Google, GitHub, Facebook and Apple.</p>
          {error && <p className="settingsError" role="alert">{error}</p>}
          <button type="button" className="igButton settingsSubmit" disabled={isBusy} onClick={start}>Set up</button>
        </>
      )}
    </div>
  );
}

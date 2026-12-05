import { PhonelinkLockRounded } from "@mui/icons-material";
import { TwoFactorCard } from "../pages/settings/SignInSection";
import "../pages/auth/auth.css";
import "../pages/settings/settings.css";
import "./admin.css";

/** Shown instead of the admin tools until the administrator turns on two-factor authentication. */
export default function AdminMfaSetup({ onContinue }) {
  return (
    <main id="main-content" className="settingsSection adminMfaSetup">
      <h1><PhonelinkLockRounded aria-hidden="true" /> Turn on two-factor authentication</h1>
      <p className="settingsLead">
        Administrator accounts must use an authenticator app. Admin tools stay locked until it's on.
      </p>
      <TwoFactorCard />
      <p className="settingsLead">Saved your recovery codes? Continue once two-factor authentication shows as on.</p>
      <button type="button" className="igButton" onClick={onContinue}>Continue to admin tools</button>
    </main>
  );
}

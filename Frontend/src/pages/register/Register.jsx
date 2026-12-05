import { useEffect, useRef, useState } from "react";
import { Link, useSearchParams } from "react-router-dom";
import { AddAPhotoOutlined, CelebrationRounded, PhotoCameraRounded } from "@mui/icons-material";
import AuthShell from "../auth/AuthShell";
import SocialButtons from "../auth/SocialButtons";
import {
  AuthError,
  FloatingField,
  OtpInput,
  PasswordMeter,
  PasswordToggle,
  useCountdown,
} from "../auth/AuthFields";
import {
  apiError,
  checkAvailability,
  confirmCode,
  isEmail,
  isUsername,
  login,
  register,
  sendCode,
  updateSettings,
} from "../../utils/account";
import { startSession, updateSessionProfile } from "../../utils/session";
import { honeypotProps } from "../../utils/botCheck";
import { POLICY_VERSION } from "../../utils/privacy";
import { completeSocialSignUp, fetchPendingSignUp, startSocialSignIn } from "../../utils/social";

const minimumAge = 13;
const steps = ["details", "verify", "profile", "done"];

function ageFrom(dob) {
  if (!dob) return null;
  const birth = new Date(dob);
  const now = new Date();
  const age = now.getFullYear() - birth.getFullYear();
  const beforeBirthday = now.getMonth() < birth.getMonth() ||
    (now.getMonth() === birth.getMonth() && now.getDate() < birth.getDate());
  return beforeBirthday ? age - 1 : age;
}

/** Debounced availability lookup; status is "checking" | "valid" | "invalid" | undefined. */
function useAvailability(field, value, isFormatValid) {
  const [state, setState] = useState({ status: undefined, suggestion: null });

  useEffect(() => {
    if (!value) {
      setState({ status: undefined, suggestion: null });
      return undefined;
    }
    if (!isFormatValid) {
      setState({ status: "invalid", suggestion: null });
      return undefined;
    }
    setState((prev) => ({ ...prev, status: "checking" }));
    let isActive = true;
    const timer = setTimeout(async () => {
      try {
        const result = await checkAvailability({ [field]: value });
        const available = result[`${field}Available`];
        if (isActive) setState({ status: available ? "valid" : "invalid", suggestion: result.suggestedUsername });
      } catch {
        if (isActive) setState({ status: undefined, suggestion: null });
      }
    }, 450);
    return () => { isActive = false; clearTimeout(timer); };
  }, [field, value, isFormatValid]);

  return state;
}

/**
 * Sign up: email and details -> confirmation code ->
 * profile photo & bio -> welcome. The code is delivered through Service Bus and
 * the Azure Function; the photo is stored in Azure Blob Storage.
 */
export default function Register() {
  const [params] = useSearchParams();
  // A new social sign-in comes back to /register?social=1 to finish the account.
  const [step, setStep] = useState(params.get("social") === "1" ? "social" : "details");
  const [account, setAccount] = useState(null);
  const stepIndex = Math.max(0, steps.indexOf(step === "social" ? "details" : step));

  return (
    <AuthShell footer={step === "details" ? <>Have an account? <Link to="/login">Log in</Link></> : null}>
      <div className="authProgress" aria-hidden="true">
        {steps.slice(0, 3).map((name, index) => (
          <span key={name} className={index === stepIndex ? "isActive" : index < stepIndex ? "isDone" : ""} />
        ))}
      </div>

      <div key={step} className="authStep">
        {step === "details" && (
          <DetailsStep onCreated={(created) => { setAccount(created); setStep("verify"); }} />
        )}
        {step === "social" && (
          <SocialSignUpStep
            onNeedsVerification={(created) => { setAccount(created); setStep("verify"); }}
            onSignedIn={(created) => { setAccount(created); setStep("profile"); }}
          />
        )}
        {step === "verify" && account && <VerifyStep account={account} onVerified={() => setStep("profile")} />}
        {step === "profile" && account && <ProfileStep account={account} onDone={() => setStep("done")} />}
        {step === "done" && account && <WelcomeStep account={account} />}
      </div>
    </AuthShell>
  );
}

function DetailsStep({ onCreated }) {
  const [contact, setContact] = useState("");
  const [name, setName] = useState("");
  const [username, setUsername] = useState("");
  const [usernameTouched, setUsernameTouched] = useState(false);
  const [password, setPassword] = useState("");
  const [showPassword, setShowPassword] = useState(false);
  const [dob, setDob] = useState("");
  const [acceptedTerms, setAcceptedTerms] = useState(false);
  const [acknowledgedPrivacy, setAcknowledgedPrivacy] = useState(false);
  const [guardianGrant, setGuardianGrant] = useState("");
  const [website, setWebsite] = useState("");
  const [isLoading, setIsLoading] = useState(false);
  const [error, setError] = useState("");

  const trimmedContact = contact.trim();
  const contactFormatValid = isEmail(trimmedContact);
  const age = ageFrom(dob);
  const eligible = age !== null && age >= minimumAge && (age >= 18 || guardianGrant.trim().length === 64);
  const contactCheck = useAvailability("email", eligible ? trimmedContact : "", eligible && contactFormatValid);
  const usernameCheck = useAvailability("username", eligible ? username : "", eligible && isUsername(username));

  // Suggest a username from the full name until the member edits it themselves.
  useEffect(() => {
    if (!eligible || usernameTouched || name.trim().length < 2) return undefined;
    const timer = setTimeout(async () => {
      try {
        const result = await checkAvailability({ name: name.trim() });
        if (result.suggestedUsername) setUsername(result.suggestedUsername);
      } catch {
        // Suggestions are a convenience.
      }
    }, 500);
    return () => clearTimeout(timer);
  }, [name, usernameTouched, eligible]);

  const canSubmit =
    contactFormatValid && contactCheck.status === "valid" &&
    name.trim().length > 0 &&
    usernameCheck.status === "valid" &&
    password.length >= 8 &&
    eligible && acceptedTerms && acknowledgedPrivacy;

  const submit = async (event) => {
    event.preventDefault();
    if (!canSubmit || isLoading) return;
    setIsLoading(true);
    setError("");
    try {
      const created = await register({
        Name: name.trim(),
        Username: username,
        Email: trimmedContact,
        Password: password,
        Dob: new Date(dob).toISOString(),
        Website: website,
        AcceptTerms: acceptedTerms,
        AcknowledgePrivacy: acknowledgedPrivacy,
        PolicyVersion: POLICY_VERSION,
        ...(age < 18 ? { GuardianGrant: guardianGrant.trim() } : {}),
      });
      onCreated({ ...created, password, target: created.verificationTarget || trimmedContact });
    } catch (err) {
      setError(apiError(err, "We couldn't create your account. Please try again."));
      setIsLoading(false);
    }
  };

  let contactStatus;
  let contactHint;
  if (trimmedContact) {
    if (!contactFormatValid) {
      contactStatus = trimmedContact.length > 6 ? "invalid" : undefined;
      contactHint = "Enter a valid email address.";
    } else {
      contactStatus = contactCheck.status;
      if (contactCheck.status === "invalid") {
        contactHint = "Another account is using this email.";
      }
    }
  }

  return (
    <form className="authForm" onSubmit={submit} noValidate>
      <input {...honeypotProps} value={website} onChange={(e) => setWebsite(e.target.value)} />
      <p className="authSubtitle" style={{ fontSize: 16, fontWeight: 600 }}>
        Sign up to see photos and videos from your friends.
      </p>
      <SocialButtons verb="Sign up" divider="bottom" />

      <FloatingField label="Birthday" type="date" value={dob} onChange={setDob} max={new Date().toISOString().slice(0, 10)}
        hint={dob && age < minimumAge ? `You need to be at least ${minimumAge} to sign up.` : "Used for age eligibility; not displayed on your public profile."} />
      {age !== null && age >= minimumAge && age < 18 && <div className="policyIncomplete">
        <p>A verified guardian must give permission before you enter account details. Ask your parent or lawful guardian to use <Link to="/guardian-consent" target="_blank" rel="noopener">Guardian consent</Link>.</p>
        <FloatingField label="Guardian registration permission code" value={guardianGrant} onChange={setGuardianGrant} maxLength={64} />
      </div>}
      <fieldset disabled={!eligible} style={{ border: 0, padding: 0, margin: 0, minWidth: 0 }}>
      <FloatingField
        label="Email address"
        type="email"
        inputMode="email"
        autoComplete="email"
        value={contact}
        onChange={setContact}
        status={contactStatus}
        hint={contactHint}
        autoFocus
      />
      <FloatingField label="Full name" value={name} onChange={setName} autoComplete="name" maxLength={60} />
      <FloatingField
        label="Username"
        value={username}
        onChange={(value) => { setUsernameTouched(true); setUsername(value.toLowerCase().replace(/\s/g, "")); }}
        autoComplete="username"
        maxLength={30}
        status={usernameCheck.status}
        hint={
          username && !isUsername(username)
            ? "Use 3-30 letters, numbers, periods or underscores."
            : usernameCheck.status === "invalid" ? "This username isn't available." : undefined
        }
      />
      {usernameCheck.status === "invalid" && usernameCheck.suggestion && (
        <div className="authSuggestions">
          <span className="authFieldHint">Try:</span>
          <button type="button" onClick={() => { setUsernameTouched(true); setUsername(usernameCheck.suggestion); }}>
            {usernameCheck.suggestion}
          </button>
        </div>
      )}
      <FloatingField
        label="Password"
        type={showPassword ? "text" : "password"}
        value={password}
        onChange={setPassword}
        autoComplete="new-password"
        status={password.length >= 8 ? "valid" : undefined}
        hint={password && password.length < 8 ? "Use at least 8 characters." : undefined}
        action={password && <PasswordToggle visible={showPassword} onToggle={() => setShowPassword((v) => !v)} />}
      />
      <PasswordMeter password={password} />
      <label className="consentCheck"><input type="checkbox" checked={acceptedTerms} onChange={(e) => setAcceptedTerms(e.target.checked)} /><span>I accept the <Link to="/legal/terms" target="_blank" rel="noopener">Terms of service</Link>.</span></label>
      <label className="consentCheck"><input type="checkbox" checked={acknowledgedPrivacy} onChange={(e) => setAcknowledgedPrivacy(e.target.checked)} /><span>I have read the <Link to="/legal/privacy" target="_blank" rel="noopener">Privacy Policy</Link> and understand how my account data is used.</span></label>
      <p className="authTerms">We'll send a code to confirm your email before you can access your account. Optional external media has separate <Link to="/legal/cookies" target="_blank" rel="noopener">privacy choices</Link>.</p>
      </fieldset>

      <button type="submit" className={`authPrimary ${isLoading ? "isLoading" : ""}`} disabled={!canSubmit || isLoading}>
        <span>Sign up</span>
      </button>
      <AuthError message={error} />
    </form>
  );
}

/**
 * Finishes a sign-up that started with Google, GitHub, Facebook or Apple: the provider gave us who
 * they are; the same birthday, guardian, username and terms rules as any sign-up still apply.
 */
function SocialSignUpStep({ onNeedsVerification, onSignedIn }) {
  const [pending, setPending] = useState(undefined);
  const [contact, setContact] = useState("");
  const [name, setName] = useState("");
  const [username, setUsername] = useState("");
  const [usernameTouched, setUsernameTouched] = useState(false);
  const [dob, setDob] = useState("");
  const [acceptedTerms, setAcceptedTerms] = useState(false);
  const [acknowledgedPrivacy, setAcknowledgedPrivacy] = useState(false);
  const [guardianGrant, setGuardianGrant] = useState("");
  const [website, setWebsite] = useState("");
  const [isLoading, setIsLoading] = useState(false);
  const [error, setError] = useState("");

  useEffect(() => {
    fetchPendingSignUp()
      .then((data) => { setPending(data); setName(data.name || ""); })
      .catch(() => setPending(null));
  }, []);

  const needsEmail = pending && !pending.email;
  const trimmedContact = contact.trim();
  const age = ageFrom(dob);
  const eligible = age !== null && age >= minimumAge && (age >= 18 || guardianGrant.trim().length === 64);
  const contactCheck = useAvailability("email", eligible && needsEmail ? trimmedContact : "", eligible && needsEmail && isEmail(trimmedContact));
  const usernameCheck = useAvailability("username", eligible ? username : "", eligible && isUsername(username));

  useEffect(() => {
    if (!eligible || usernameTouched || name.trim().length < 2) return undefined;
    const timer = setTimeout(async () => {
      try {
        const result = await checkAvailability({ name: name.trim() });
        if (result.suggestedUsername) setUsername(result.suggestedUsername);
      } catch {
        // Suggestions are a convenience.
      }
    }, 500);
    return () => clearTimeout(timer);
  }, [name, usernameTouched, eligible]);

  if (pending === undefined) return <div className="igSpinner" />;
  if (pending === null) {
    return (
      <div className="authForm">
        <p className="authNotice" role="alert">That sign-in expired. Please start again.</p>
        <SocialButtons verb="Sign up" divider="none" />
        {/* A full load: /register?social=1 and /register share one page instance. */}
        <a className="authLink" href="/register">Sign up with email instead</a>
      </div>
    );
  }

  const canSubmit = eligible && acceptedTerms && acknowledgedPrivacy && name.trim().length > 0 &&
    usernameCheck.status === "valid" && (!needsEmail || (isEmail(trimmedContact) && contactCheck.status === "valid"));

  const submit = async (event) => {
    event.preventDefault();
    if (!canSubmit || isLoading) return;
    setIsLoading(true);
    setError("");
    try {
      const result = await completeSocialSignUp({
        acceptTerms: acceptedTerms,
        acknowledgePrivacy: acknowledgedPrivacy,
        policyVersion: POLICY_VERSION,
        guardianGrant: age < 18 ? guardianGrant.trim() : undefined,
        name: name.trim(),
        dob: new Date(dob).toISOString(),
        email: needsEmail ? trimmedContact : undefined,
        username,
        website,
      });
      if (result.signedIn) {
        startSession(result.session);
        onSignedIn({ id: result.session.id, username: result.session.username });
      } else {
        onNeedsVerification({ ...result, target: result.verificationTarget, socialProvider: pending.provider });
      }
    } catch (err) {
      setError(apiError(err, "We couldn't create your account. Please try again."));
      setIsLoading(false);
    }
  };

  return (
    <form className="authForm" onSubmit={submit} noValidate>
      <input {...honeypotProps} value={website} onChange={(e) => setWebsite(e.target.value)} />
      <p className="authSubtitle" style={{ fontSize: 16, fontWeight: 600 }}>
        Finish signing up with {pending.provider}
      </p>
      {pending.email && (
        <p className="authNotice">
          {pending.email}{pending.emailVerified ? " (verified by " + pending.provider + ")" : " (we'll send you a code to confirm it)"}
        </p>
      )}

      <FloatingField label="Birthday" type="date" value={dob} onChange={setDob} max={new Date().toISOString().slice(0, 10)}
        hint={dob && age < minimumAge ? `You need to be at least ${minimumAge} to sign up.` : "Used for age eligibility; not displayed on your public profile."} />
      {age !== null && age >= minimumAge && age < 18 && <div className="policyIncomplete">
        <p>A verified guardian must give permission first. Ask your parent or lawful guardian to use <Link to="/guardian-consent" target="_blank" rel="noopener">Guardian consent</Link>.</p>
        <FloatingField label="Guardian registration permission code" value={guardianGrant} onChange={setGuardianGrant} maxLength={64} />
      </div>}
      <fieldset disabled={!eligible} style={{ border: 0, padding: 0, margin: 0, minWidth: 0 }}>
        {needsEmail && (
          <FloatingField label="Email address" type="email" inputMode="email" autoComplete="email" value={contact} onChange={setContact}
            status={trimmedContact ? (isEmail(trimmedContact) ? contactCheck.status : "invalid") : undefined}
            hint={contactCheck.status === "invalid" && isEmail(trimmedContact) ? "Another account is using this email." : `${pending.provider} didn't share an email, so we need one to keep your account safe.`} />
        )}
        <FloatingField label="Full name" value={name} onChange={setName} autoComplete="name" maxLength={60} />
        <FloatingField
          label="Username"
          value={username}
          onChange={(value) => { setUsernameTouched(true); setUsername(value.toLowerCase().replace(/\s/g, "")); }}
          autoComplete="username"
          maxLength={30}
          status={usernameCheck.status}
          hint={username && !isUsername(username) ? "Use 3-30 letters, numbers, periods or underscores." : usernameCheck.status === "invalid" ? "This username isn't available." : undefined}
        />
        <label className="consentCheck"><input type="checkbox" checked={acceptedTerms} onChange={(e) => setAcceptedTerms(e.target.checked)} /><span>I accept the <Link to="/legal/terms" target="_blank" rel="noopener">Terms of service</Link>.</span></label>
        <label className="consentCheck"><input type="checkbox" checked={acknowledgedPrivacy} onChange={(e) => setAcknowledgedPrivacy(e.target.checked)} /><span>I have read the <Link to="/legal/privacy" target="_blank" rel="noopener">Privacy Policy</Link> and understand how my account data is used.</span></label>
      </fieldset>

      <button type="submit" className={`authPrimary ${isLoading ? "isLoading" : ""}`} disabled={!canSubmit || isLoading}>
        <span>Create account</span>
      </button>
      <AuthError message={error} />
    </form>
  );
}

function VerifyStep({ account, onVerified }) {
  const [sent, setSent] = useState(account.verification || null);
  const [code, setCode] = useState("");
  const [isLoading, setIsLoading] = useState(false);
  const [error, setError] = useState(account.verificationError || "");
  const [codeError, setCodeError] = useState(false);
  const [resendIn, startResendTimer] = useCountdown(30);
  const requested = useRef(false);

  const request = async () => {
    setError("");
    try {
      setSent(await sendCode(account.target, "Verify"));
      startResendTimer();
    } catch (err) {
      setError(apiError(err, "We couldn't send your code."));
    }
  };

  useEffect(() => {
    // StrictMode mounts effects twice in development; send only one code.
    if (requested.current) return;
    requested.current = true;
    if (account.verification) { startResendTimer(); return; }
    if (account.verificationError) return;
    request();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  const verify = async (value = code) => {
    if (value.length !== 6 || isLoading) return;
    setIsLoading(true);
    setError("");
    setCodeError(false);
    try {
      await confirmCode(account.target, "Verify", value);
      if (account.socialProvider) {
        // Social accounts have no password: sign in with the provider again (usually one click).
        startSocialSignIn(account.socialProvider, "/settings");
        return;
      }
      // Sign in with the password they just chose so the flow continues seamlessly.
      startSession(await login(account.username, account.password));
      onVerified();
    } catch (err) {
      setCodeError(true);
      setError(apiError(err, "That code isn't valid."));
      setIsLoading(false);
    }
  };

  return (
    <form className="authForm" onSubmit={(e) => { e.preventDefault(); verify(); }} noValidate>
      <div className="authWelcome" style={{ paddingTop: 0 }}>
        <div className="authWelcomeIcon" style={{ width: 72, height: 72, fontSize: 32 }}>
          ✉️
        </div>
        <h1 className="authTitle">Confirm your email</h1>
        <p className="authSubtitle">
          Enter the 6-digit code we sent to <strong>{sent?.destination || account.target}</strong>.
        </p>
      </div>

      <OtpInput
        value={code}
        onChange={(value) => { setCode(value); setCodeError(false); }}
        onComplete={verify}
        disabled={isLoading}
        hasError={codeError}
      />

      <div className="otpMeta">
        <span>{sent ? "Code expires in 10 minutes" : error ? "Request a new code to continue" : "Sending code…"}</span>
        {resendIn > 0 ? (
          <span>Resend in 0:{String(resendIn).padStart(2, "0")}</span>
        ) : (
          <button type="button" className="igLinkButton" onClick={request}>Resend code</button>
        )}
      </div>

      <button type="submit" className={`authPrimary ${isLoading ? "isLoading" : ""}`} disabled={code.length !== 6 || isLoading}>
        <span>Next</span>
      </button>

      <AuthError message={error} />
    </form>
  );
}

function ProfileStep({ account, onDone }) {
  const [file, setFile] = useState(null);
  const [preview, setPreview] = useState(null);
  const [bio, setBio] = useState("");
  const [isSaving, setIsSaving] = useState(false);
  const [error, setError] = useState("");

  useEffect(() => () => preview && URL.revokeObjectURL(preview), [preview]);

  const choose = (selected) => {
    if (!selected?.type.startsWith("image/")) return;
    setFile(selected);
    setPreview(URL.createObjectURL(selected));
  };

  const save = async () => {
    if (!file && !bio.trim()) {
      onDone();
      return;
    }
    setIsSaving(true);
    setError("");
    try {
      const settings = await updateSettings(account.id, {
        ImageFile: file || undefined,
        Information: bio.trim() || undefined,
      });
      updateSessionProfile({ imagePath: settings.imagePath });
      onDone();
    } catch (err) {
      setError(apiError(err, "We couldn't save your profile."));
      setIsSaving(false);
    }
  };

  return (
    <div className="authForm">
      <h1 className="authTitle">Add a profile photo</h1>
      <p className="authSubtitle">Add a profile photo so your friends know it's you.</p>

      <label className="authAvatarPicker">
        {preview ? (
          <span className="igRing"><img src={preview} alt="Profile preview" /></span>
        ) : (
          <span className="authAvatarPlaceholder"><AddAPhotoOutlined /></span>
        )}
        <span className="authAvatarBadge"><PhotoCameraRounded /></span>
        <input type="file" accept="image/*" hidden onChange={(e) => choose(e.target.files?.[0])} />
      </label>

      <textarea
        className="authTextarea"
        placeholder="Write a short bio (optional)"
        value={bio}
        maxLength={150}
        onChange={(e) => setBio(e.target.value)}
      />
      <span className="authFieldHint" style={{ textAlign: "right" }}>{bio.length}/150</span>

      <button type="button" className={`authPrimary ${isSaving ? "isLoading" : ""}`} onClick={save} disabled={isSaving}>
        <span>{file || bio.trim() ? "Save and continue" : "Skip for now"}</span>
      </button>
      <AuthError message={error} />
    </div>
  );
}

function WelcomeStep({ account }) {
  useEffect(() => {
    const timer = setTimeout(() => window.location.assign("/"), 3000);
    return () => clearTimeout(timer);
  }, []);

  return (
    <div className="authWelcome">
      <div className="authWelcomeIcon"><CelebrationRounded /></div>
      <h1 className="authTitle" style={{ fontSize: 22 }}>Welcome to SocialButterfly</h1>
      <p className="authSubtitle">
        You're all set, <strong>@{account.username}</strong>. Taking you to your feed…
      </p>
      <button type="button" className="authPrimary" onClick={() => window.location.assign("/")}>
        <span>Go to feed</span>
      </button>
      <button type="button" className="authLink" style={{ marginTop: 14 }} onClick={() => window.location.assign("/explore")}>
        Find people to follow
      </button>
    </div>
  );
}

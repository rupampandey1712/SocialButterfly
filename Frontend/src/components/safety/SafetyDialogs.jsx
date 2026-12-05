import { useId, useState } from "react";
import AnimatedModal from "../modal/AnimatedModal";
import { showToast } from "../toast/Toaster";
import { apiError } from "../../utils/account";
import { blockUser, reportContent, REPORT_REASONS } from "../../utils/safety";
import "./safety.css";

const targetLabels = { Post: "post", Comment: "comment", Message: "message", User: "account" };

/**
 * Report a post, comment, message or account. The member picks a reason and can add details;
 * the report goes to the administrators' review queue. Reporting is never shown to the other person.
 */
export function ReportDialog({ targetType, targetId, subject, onClose, onBlock }) {
  const [reason, setReason] = useState("");
  const [details, setDetails] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [sent, setSent] = useState(false);
  const detailsId = useId();
  const noun = targetLabels[targetType] || "content";

  const submit = async (event) => {
    event.preventDefault();
    if (!reason || busy) return;
    setBusy(true);
    setError("");
    try {
      await reportContent({ targetType, targetId, reason, details });
      setSent(true);
    } catch (err) {
      setError(apiError(err, "We couldn't send this report. Try again."));
    } finally {
      setBusy(false);
    }
  };

  return (
    <AnimatedModal onClose={onClose} className="safetyDialog" label={`Report ${noun}`}>
      {(close) => sent ? (
        <div className="safetyDone">
          <span className="safetyDoneIcon" aria-hidden="true">✓</span>
          <h2>Thanks for reporting</h2>
          <p>Our team will review this {noun}. The person you reported won't be told who reported them.</p>
          {onBlock && <button type="button" className="safetyAction" onClick={() => { close(); onBlock(); }}>Block {subject || "this account"}</button>}
          <button type="button" className="igButton" onClick={close}>Done</button>
        </div>
      ) : (
        <form onSubmit={submit}>
          <h2>Report {noun}</h2>
          <p className="safetyLead">Why are you reporting this{subject ? ` from ${subject}` : ""}?</p>
          <fieldset className="safetyReasons">
            <legend className="visuallyHidden">Reason</legend>
            {REPORT_REASONS.map((item) => (
              <label key={item.key} className={`safetyReason ${reason === item.key ? "isChosen" : ""}`}>
                <input type="radio" name="reason" value={item.key} checked={reason === item.key} onChange={() => setReason(item.key)} />
                <span>{item.label}</span>
              </label>
            ))}
          </fieldset>
          <label htmlFor={detailsId} className="safetyDetailsLabel">Anything else we should know? <span>(optional)</span></label>
          <textarea id={detailsId} className="safetyDetails" maxLength={1000} rows={3} value={details} onChange={(e) => setDetails(e.target.value)} />
          {reason === "SelfHarm" && (
            <p className="safetyNote">If someone is in immediate danger, contact local emergency services. In India you can call 112, or the Tele-MANAS mental health line on 14416.</p>
          )}
          {error && <p className="safetyError" role="alert">{error}</p>}
          <div className="safetyButtons">
            <button type="button" className="igButton secondary" onClick={close}>Cancel</button>
            <button type="submit" className="igButton" disabled={!reason || busy}>{busy ? "Sending…" : "Submit report"}</button>
          </div>
        </form>
      )}
    </AnimatedModal>
  );
}

/** Confirm blocking someone, with a plain description of what blocking does. */
export function BlockDialog({ user, onClose, onBlocked }) {
  const [busy, setBusy] = useState(false);
  const name = user?.name || "this person";
  return (
    <AnimatedModal onClose={onClose} className="safetyDialog" label={`Block ${name}`}>
      {(close) => (
        <div>
          <h2>Block {name}?</h2>
          <ul className="safetyList">
            <li>You won't see each other's profile, posts, stories or comments.</li>
            <li>They can't message you, follow you or send a friend request.</li>
            <li>Any follow or friendship between you is removed.</li>
            <li>They won't be notified. You can unblock them in Settings.</li>
          </ul>
          <div className="safetyButtons">
            <button type="button" className="igButton secondary" onClick={close}>Cancel</button>
            <button
              type="button"
              className="igButton safetyDanger"
              disabled={busy}
              onClick={async () => {
                setBusy(true);
                try {
                  await blockUser(user.id);
                  showToast(`${name} is blocked`);
                  close();
                  onBlocked?.();
                } catch (err) {
                  showToast(apiError(err, "Couldn't block this account"));
                  setBusy(false);
                }
              }}
            >
              Block
            </button>
          </div>
        </div>
      )}
    </AnimatedModal>
  );
}

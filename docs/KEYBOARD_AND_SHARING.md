# Keyboard, sharing, and emoji

Use the **?** button or press **?** to see keyboard shortcuts. Navigation shortcuts
work outside text fields and dialogs: **H** home, **E** explore, **M** messages,
**P** profile, **N** new post, and **/** search. **Ctrl+K** (**Cmd+K** on Mac)
opens people search, including from a text field, when no dialog is open. Other
browser shortcuts with Ctrl, Cmd, or Alt are preserved. Tab and Shift+Tab move through controls; Escape closes the
top dialog and restores focus.

In the feed, **J** and **K** focus the next and previous post. **L** toggles a
like, **C** opens comments, and **S** opens sharing for the focused post, or the
first visible post if none is focused.

In chat, Enter sends and Shift+Enter adds a line. Input-method composition does
not send prematurely. In the post caption field, Ctrl+Enter (Cmd+Enter on Mac)
publishes the post.

In chat contacts, **Up/Down** moves focus and **Home/End** jumps to the first/last
contact. **Enter** or **Space** opens the focused conversation. In an emoji
search, **Down** focuses the first result. Arrow keys move through the emoji
grid, **Home/End** jumps to its first/last choice, and **Enter/Space** selects it.
In the share dialog, **Ctrl+Enter** (**Cmd+Enter** on Mac) sends to the selected
recipients. Enter alone keeps a new line in the optional message.

The paper-plane **Share** button on a post opens a searchable list of friends,
followers, and people you follow. Choose one or more recipients, optionally add
a message, and send. The existing authenticated `/api/Chat` endpoint queues one
message per recipient containing the post's canonical `/p/{id}` link. No new API
or database schema is needed. Chat renders same-origin post links as **View
shared post** links. Copy link is also available, including when connections
cannot be loaded.

If only some sends fail, successful recipients are deselected. Retrying sends
only to the remaining recipients and reuses client message IDs for unchanged
content. A queued response indicates acceptance by the existing chat service;
it does not imply the recipient has read the message.

Use the smiley button in captions, comments, chat, story text, and share notes.
Search emoji by name or choose a category. Selecting an emoji inserts it at the
saved cursor position, replaces selected text, and respects the field's length
limit without splitting the emoji. The picker supports Tab, Enter, and Escape.
Emoji appearance follows the device's native color emoji font.

## Sharing outside the app

The post share dialog also offers **WhatsApp**, **Email**, **Bluetooth / nearby**,
and **More apps**. These share the canonical post link and the optional message;
selected in-app recipients and attachments remain part of the direct-message flow.

- WhatsApp opens its contact chooser with an encoded message and link.
- Email opens the configured mail app with an encoded subject/body; the user picks
  recipients and sends it.
- More apps calls the browser's native device share menu when available.
- Bluetooth / nearby offers a small `socialbutterfly-post-{id}.txt` link file to
  the device share menu when file sharing is supported. Otherwise it downloads the
  file so the user can send it through their operating system's Bluetooth or
  nearby-sharing feature. A rejected share also offers **Save link file**.

The website cannot force Bluetooth to appear as a share target, pair devices or
confirm delivery. Targets depend on the browser, installed apps and operating
system. Native sharing runs directly from the user's click on HTTPS; cancellations
do not send direct messages, show a false success notice or start an unsolicited
download. Unicode, emoji and query characters are encoded safely. The share menu
remains usable if loading friends/connections fails.

While the application is hosted on localhost, its links only open on that machine.
The dialog explains this; friends on other devices need a publicly reachable app
deployment and may need to sign in to open posts. The app builds links from the
current origin, so public hosting uses the public address automatically.

Validated on 2026-11-12: all 59 frontend tests passed, including external-link
encoding, emoji/header-injection handling, native cancellation, link-file contents,
download cleanup and ensuring external sharing never queues a direct message.
Both Docker images built, the live HTTPS asset contains the new controls, and
10 Nginx checks plus four Postman admin/header assertions passed after deployment.
Native share targets were mocked in tests; no external messages or physical
Bluetooth transfers were sent. The automated browser preview timed out, so the
dialog was not visually inspected in this environment.

Ctrl/Cmd+Enter on an external-share control does not trigger an in-app send.

References: [WhatsApp prefilled sharing links](https://faq.whatsapp.com/5913398998672934),
[native Web Share behavior and file support](https://developer.mozilla.org/en-US/docs/Web/API/Navigator/share).

# Media attachment contract

The .NET API supports one image, GIF, video, or audio attachment per message or
comment, with an optional caption. Posts already accept these media types; stories
also accept audio as their main media. Story replies and share notes use chat.

`POST /api/Media` accepts multipart `file` (maximum 50 MB) and returns
`{ id, url, type, name, contentType, size }`. Type is image/gif/video/audio.
Extensions, MIME families and file signatures are checked. GIFs are uploaded files;
no external GIF service or API key is required.

`GET /api/Media/{id}` streams a private attachment with range support. Only its
uploader, participants in a message containing it, or authenticated readers of a
comment containing it may read it. Storage URLs are never accepted from clients.
`DELETE /api/Media/{id}` removes an uploader's unused attachment; linked files
cannot be deleted through that route.

Existing JSON `POST /api/Chat` and `POST /api/Comment` gain optional `attachmentId`.
Text may be empty when an attachment is present. An attachment must belong to the
authenticated author. Conversation, inbox and comment DTOs gain `attachment`.
Client message IDs continue to provide idempotency, including attachments.
Queue payloads gain optional `attachmentId`; old text-only messages remain valid.

The shared client picker previews files before sending and uploads on submission.
Failed sends retain the selection and reuse a successful upload on retry. Removal
clears the selection; animated GIFs remain animated and audio/video have controls.
Posts retain their existing 80 MB limit and stories retain 50 MB.

## Validation

The additive `AddMediaAttachments` migration was applied to local Docker SQL
Server. API and Functions images were rebuilt together. The backend regression
suite passed 179 tests; the frontend suite passed 31 tests. Tests cover private
access, attachment ownership, file validation, comments, attachment-only messages,
retained selections after errors, and upload/message-ID reuse on retry.

Live checks used separate Ava and Leo cookie sessions against the running Vite
proxy, .NET API, SQL Server and Azurite. PNG, two-frame GIF, WAV and a real MP4
each uploaded, sent, appeared in the conversation and downloaded with identical
SHA-256 hashes. Downloads returned 401 anonymously and 404 for Leo before sending;
after sending, Leo received 200 and byte-range requests returned 206. Replays did
not create duplicate messages. A GIF comment and an audio story also succeeded,
and Functions logged successful delivery workflows. Browser playback interaction
was not automated; player controls are covered by component tests.

Ignored fixtures and the repeatable local check are in `storage/media-smoke/`.
The video fixture is Mozilla's [CC0 flower video](https://interactive-examples.mdn.mozilla.net/media/cc0-videos/flower.mp4).
The existing Postman executable does not implement `postman status`, so validation
uses the repository tests and live HTTP checks rather than claiming a collection run.

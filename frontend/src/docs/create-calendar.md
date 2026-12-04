# Create your first calendar

Once your private DayDropCal instance is running, you can build a different 24-door calendar for every person. You do not need to finish December before inviting anyone.

## 1. Sign in as the organizer

Open the `/admin/login` page on your own calendar's hostname. Enter the administrator email specified during [instance setup](/setup). Open the email link and confirm sign-in. This is a separate administrator session; recipients use the normal home page.

## 2. Add a recipient

In **Recipients & test calendars**, choose **Create a recipient**.

- **Display name:** the name they will see on their calendar.
- **Email address:** the address where they receive sign-in links and email surprises.
- **Time Zone:** choose where they live, such as Central — Chicago or Berlin. Select a different **Time zone region** to see more cities. Doors open at midnight in the selected time zone.
- **Create a practice calendar:** enable this for a fictional test recipient only. You can simulate any date and reset their progress. The practice date and time is entered in UTC (for example, 18:00 UTC is noon in Chicago during December).

![Create a fictional recipient in the studio](/guide-assets/admin-recipient.webp)

After creating the recipient, review the settings in their card. **Allow this person to sign in** controls access. **Send email surprises automatically** means an Email surprise item is sent as soon as the recipient opens its door or finishes the challenge that unlocks it. Turn it off if you'd prefer them to press **Send this email** themselves. It does not control daily reminders or the separate **Email my gift** button.

![Recipient settings with the automatic email explanation](/guide-assets/admin-settings.webp)

## 3. Add the first surprises

Open **Calendar studio**, select a recipient, and click **Create 24-day calendar**. Use **Show progress** when you want to see how many doors, challenges and email surprises the recipient has completed. Pick a numbered day and choose a **Content type**, then **Add item**. Add as many as you need (up to 40 per door). For example:

1. Message: “Remember our snowy walk?”
2. Trivia question: “What did we build that day?”
3. Photo: upload the memory. On the photo, set **Show after** to the trivia question.

Items appear in the displayed order. **Show after** appears only when you have an earlier challenge, video or email to choose from (or an existing dependency needs fixing). **When the door opens** means a normal visible item; selecting an earlier challenge, video or email means the item stays hidden until that challenge is completed, the video starts playing, or the email is sent. Multiple items can depend on the same earlier item. For messages and email bodies, the formatted text editor has Write and Preview tabs and a formatting toolbar. Videos and Spotify tracks can optionally load and attempt to play automatically; playback still depends on the recipient’s browser and the external provider. Move items with the arrows or drag handle. Use **Copy or repeat calendar content** to reuse a day or editable days from another recipient. Private gift codes are never copied.

![The calendar studio with fictional content](/guide-assets/admin-studio.webp)

See [all twelve content types, settings and examples](/content-types).

## 4. Preview, save, and publish

- **Save draft** stores your edited doors and gift assignments privately without uploading the whole calendar again. Recipients still see the last published version.
- **Preview this door** lets you see the recipient's view. Check the “Pretend … is completed”, “Pretend video … has started playing”, or “Pretend email … was sent” boxes to see dependent surprises. Preview uses your current edits without saving or publishing. Nothing is actually emailed and no real progress is recorded.
- **Publish calendars** publishes all recipients’ saved drafts. **Publish selected calendar** (below the recipient selector) publishes only that person, so other unfinished or conflicting drafts do not block them. **Discard selected draft changes** restores only that person’s last published calendar; it preserves all other drafts and progress. The app checks that published items are complete, their dependencies are valid, and photos and gift codes exist.

![Preview a fictional door, including the photo unlocked after trivia](/guide-assets/admin-preview.webp)

The studio remembers your recipient and selected day when you reload the same browser tab. Unsaved edits are retained in tab-local recovery storage when available; use **Save draft** for durable storage and access on another device. Explicit sign-out clears tab-local recovery.

**Start small!** You can publish just days 1 and 2 and fill the rest as December progresses. All 24 doors appear on the recipient's calendar immediately; future locked doors look the same whether you have written them or not. New drafts or edits to future doors do not send a notification or expose the future content. Every door remains editable, even after it has been opened. You can correct messages, replace photos and add new surprises without losing existing progress. Keep items with saved answers, started videos, sent emails and revealed gift codes unchanged, except that you can increase the maximum tries on a riddle or trivia question. If a recipient runs out, raise Maximum tries (up to 20) and publish; their previous attempts are retained. To change a previously completed item on a practice calendar, reset its practice progress first. If an empty door's date passes, it will gently ask the recipient to check back; you can still add and publish its first content.

![All 24 doors appear, with future days locked](/guide-assets/calendar-grid.webp)

## 5. Invite family and test the experience

After publishing, open **Recipients & test calendars** and choose **Send invitation** on the recipient's card. Edit the personalized invitation and email subject. Choose **Send Email** to send it through your configured email provider, **Copy Invitation** to share the edited message yourself, or **Cancel** to close the editor without sending. The invitation uses your permanent calendar URL (not an expiring sign-in token). Each recipient requests their own passwordless sign-in link. Creating or publishing a calendar never sends invitations automatically. The **Welcome page** tab in admin lets you personalize the public sign-in heading and message, and the headline and description shown to signed-in recipients above their calendar doors. Save those settings directly; no calendar publication is needed. Remember that sign-in text is public. December and the season year are determined by the configured Advent calendar year, not today’s month. They can revisit opened doors and use Settings to install the calendar and opt into reminders.

- On iPhone or iPad, open the site in Safari and use Share → Add to Home Screen. Open the installed app and sign in if prompted.
- On Android, open the site in Chrome and use Install app or Add to Home screen when offered.
- Test notifications and email on your own device before inviting everyone. For a practice calendar, set the simulated time, open the published door as that recipient, then reset practice progress when needed.

## 6. Work together with another administrator

The original administrator is the **owner**. Sign in as the owner, open the **Administrators** tab, and add the other person's name and email. Share the administrator sign-in link shown there. They use their own passwordless email sign-in; they do not need an Azure account. The same email can also have a separate recipient calendar.

Additional administrators can author, preview, save, publish, manage recipients and invitations, and customize the welcome page. Only the owner can add, remove or restore administrator access. In a fictional preview instance, the captured-email mailbox is also owner-only. Removing access signs that administrator out on all devices and invalidates outstanding sign-in links. The owner cannot be removed.

Multiple administrators share one draft. Work on different doors when possible. The studio checks for other saves while it is open, refreshes a clean draft, and merges non-overlapping edits when you save. If two administrators change the same door or gift, the second save reports a conflict and preserves the unsaved edits. Download a draft backup before reloading, then copy the conflicting content manually. Do not use Restore draft backup to resolve a conflict; restoring a full backup replaces the entire shared draft, including other administrators’ work. Welcome-page and recipient settings also reject stale saves. Publishing requires the latest shared draft; review other administrators' changes before publishing.

## 7. Keep a backup and update safely

Download a draft backup from Calendar studio for a private JSON export. This includes content and gift assignments, not the photo bytes; back up the private media and state storage separately. Never commit the export or real photos to GitHub. Use **Restore draft backup (.json)** only with the matching storage account; restoring changes the draft only until you publish. You can use the recipient card to disable sign-in or sign a person out everywhere.

[Explore the fictional live demo](/demo) · [Content types and recipes](/content-types)

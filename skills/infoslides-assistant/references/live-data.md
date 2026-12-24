# Live data: slides that update themselves

## Contents

1. Fixed or live? Decide first
2. Pushed data: the loop
3. Designing a template that reads well on a screen
4. The data schema
5. Pulled sources: weather, news, calendars
6. How often it reaches the screen
7. Plans

## 1. Fixed or live? Decide first

**A fixed slide** (a picture, a PowerPoint or PDF page, an AI-designed slide) is right when the
content changes rarely or on a human schedule: a welcome message, opening hours, a seasonal offer.
It is cheaper, works on every plan and cannot go stale.

**A live slide** is right when the content has a source of truth that changes by itself and would
be embarrassing out of date: a queue number, today's soup, sales figures, the next departure,
scores, the weather.

Two kinds of live slide:

- **Pushed:** the person's own system knows the data (a queue system, a till, meters, a
  scoreboard, a spreadsheet script) and sends it to InfoSlides. Every plan includes one.
- **From a spreadsheet:** the person already keeps the menu, price list, class schedule or staff
  birthdays in a Google Sheet or a CSV file. InfoSlides reads it and fills a ready-made menu,
  schedule or birthday board, so editing the sheet updates the screen. It can show only
  today's rows. Every plan includes one (see "A menu, schedule or birthdays from a spreadsheet"
  below).
- **Pulled:** InfoSlides fetches it from a public service (weather, RSS news, a calendar, road
  conditions). Paid plans only.

A live slide that stops being fed goes stale. If nothing will reliably send updates, build a
fixed slide instead, and say why.

## 2. Pushed data: the loop

1. **Design and preview the template.** `preview_new_template` (`POST /v1/templates/preview`)
   with `layoutHtml`, `layoutCss` and `sampleData` returns a PNG and saves nothing. Iterate here.
2. **Save it:** `create_template` (`POST /v1/templates`) with `title`, `html`, `css` and
   `"dataMode": "push"`. Every `{{field}}` in the HTML becomes a data field.
3. **Add it to a slideshow:** `add_dynamic_slide` (`POST /v1/slideshows/{id}/slides/dynamic`) with
   the `templateId` and `"createPushKey": true`. The answer carries `sourceId` (where data goes)
   and `pushKey` (`isk_dp_...`), shown once. Give the push key to the system that will send the
   data; it can do nothing else. Keep the admin key private. More keys later:
   `create_source_key` (`POST /v1/sources/{id}/keys`).
4. **Push data:** `push_data` (`POST /v1/sources/{sourceId}/data`) with a JSON object of the
   template's fields, the whole object each time. `?dryRun=true` checks without storing. The
   answer has `receivedAt`. `update_source` (`POST /v1/slides/{slideId}/source`) lands on the same
   source.
5. **Check it:** `get_source_status` (`GET /v1/sources/{sourceId}`) shows `lastReceivedAt`,
   `isShowingData` and `hideAfterMinutes` (for a fetched source such as RSS, `lastFetchedAt`); `preview_slide` shows the slide with the real values.
   Real values are often longer than the example: look before the person does.
6. **Play it:** `play_slideshow` or `play_slideshow_find_device`, then the `playerUrl`. A live data
   board rarely wants the clock: `update_slideshow` with `{"clock": {"enabled": false}}`.

How it behaves:

- The source keeps only the latest payload; every push replaces it.
- The slide stays hidden until the first push, so nobody sees an empty layout while the person
  wires up their system. Push one payload before you play it: until then a screen has nothing to
  show, and `get_device_diagnosis` answers `WaitingForData`.
- With `hideAfterMinutes` set on the source (in the dashboard, under Sources), the slide hides
  after that long without data and returns with the next push. Suggest it for anything that stops
  overnight, like a queue.
- Payloads are checked against the template: types right, and any field the template marks required
  present. A failure is `ValidationFailed` per field. Extra fields are ignored. The fields of a
  code template come from its placeholders and are all optional, so a push without some of them is
  accepted (a dry run too) and the answer carries a `FieldsNotSent` warning naming them (not fields the layout shows only inside a `{{#field}}` section, which are meant to be left out): they show
  blank on the slide. Read the warning out and push again with the missing fields if that is not
  what the person wanted.

**Updating by hand from a phone.** When nobody has a system to send the data (a receptionist
counting people in, a front desk changing a status), every Push source has a quick update page:
large buttons built from the template's fields, no login.
`create_source_key` (`POST /v1/sources/{id}/keys`, name it after the person or desk) answers with
`quickUpdateUrl`, shown once like the key. Give that link to the person. Anyone who has it can
update that one source until the key is revoked, so send it to them alone and suggest they bookmark
it. To stop it, revoke the key: `revoke_api_key` (`DELETE /v1/apikeys/{id}`) with the key's `id`,
or in the web app under Sources.

The worked example, a clinic queue board with its HTML, CSS and a curl push:
<https://infoslides.app/blog/agents-guide-to-the-infoslides-galaxy>.

## 3. Designing a template that reads well on a screen

- Design one 1920 x 1080 screen in viewport units (`vh`, `vw`) so it scales to any display. Keep
  the smallest text around 2vh; it is read from across a room.
- Fields are text. Send values already formatted the way they should read (`"1,240"`, `"A-142"`,
  `"1.990 kr"`).
- Hide what has no value with a section: `{{#field}} ... {{/field}}` shows only when the field is
  not empty, `"0"` or `"false"`. Sections nest, so a card can hide as a whole
  (`{{#name1}}`) and still hide an optional badge inside it (`{{#left1}}`); do not nest a section
  inside one with the same field.
- Let data drive visuals through CSS: `style="--p:0{{percent}}"` with `width: calc(var(--p) * 1%)`
  draws a bar; the leading `0` keeps it empty rather than full when the value is missing.
- Send states, not colours: `class="room is-{{status}}"`, and let the CSS style `busy`, `ready`.
- Lists are numbered fields (`next1` to `next4`), each in its own section; there are no loops.
- `{{TenantLogo}}` and `{{AccentColor}}` are filled in from the workspace. They are not data fields.
- No scripts and no `@import`: plain CSS only (CSS animation works in HTML playback). Never send
  HTML inside a value.
- If the screen shows a news ticker, leave the bottom tenth of the slide free.

More on legibility: <https://infoslides.app/blog/the-squint-test-designing-for-distance>.
Portrait and odd ratios: <https://infoslides.app/blog/beyond-16-9-mastering-vertical-and-custom-ratios>.

## 4. The data schema

Through the API you do not send a schema. In code mode (`html` + `css`) it is built from the
`{{placeholders}}` in the HTML; in AI mode (`prompt`, paid plans) from the top-level fields of
`sampleJson`. Existing templates: `list_templates` (`GET /v1/templates`) shows each one's
`sampleJson`, `get_template` (`GET /v1/templates/{id}`) one in full.

When you help a person working in the web template editor instead, give them the schema to paste.
The editor's **Paste schema** takes four formats and recognises which one it is; a sample of the
data is easiest, because it also fills the preview:

```json
{ "ticket": "A-142", "room": "Room 2", "waiting": 7, "open": true, "next": ["A-143", "A-144"] }
```

The other three (a list of fields, a JSON Schema, the InfoSlides format), the four types and the
rules: <https://infoslides.app/blog/infoslides-dynamic-template-data-schema>. Field names must
match the placeholders exactly, including case.

## 5. Pulled sources: weather, news, calendars

Paid plans only (the free plan gets only its one live source: push or spreadsheet).

| The person asks | Call |
| --- | --- |
| What can be pulled | `list_adapters` (`GET /v1/adapters`), with each adapter's `configFields` form |
| The workspace's sources | `list_sources` (`GET /v1/sources`) |
| A new feed | `create_source` (`POST /v1/sources`) with `{"adapterType": "RssFeed", "name": "News", "config": {"feedUrl": "..."}, "fetchIntervalSeconds": 300}` |
| Weather for a place | `create_source` with `{"adapterType": "CurrentWeather", "name": "Akureyri weather", "config": {"latitude": 65.6835, "longitude": -18.1262, "locationName": "Akureyri"}}`. The place location is the `latitude` and `longitude` of the town or city the forecast is for, not where the person is. InfoSlides does not look up place names: use the coordinates you know for the named place, ask when the name could be several places ("Akureyri in Iceland?"), and always set `locationName`, the place name shown on the slide. Then the slide: "A slide from the source" below, then `preview_slide`. There are two weather slides with the same three config fields: `CurrentWeather` (the **Current weather** template: temperature, conditions, humidity and wind now) and `WeatherForecast` (the **Weather Forecast** template: a 3-day outlook in six 12-hour slots). "Right now" or "the temperature" is `CurrentWeather`; "forecast", "outlook", "the weekend" or "the next few days" is `WeatherForecast`. When the words leave it open ("the weather", "put weather on the screen"), ask: "The weather right now, or a 3-day outlook?" |
| Change it | `update_source_settings` (`PATCH /v1/sources/{id}`): `name`, `config`, `fetchIntervalSeconds` (at least 300), `isEnabled`. Shared sources are read-only |
| Remove it | `delete_source` (`DELETE /v1/sources/{id}`); fails while a slide or ticker uses it |
| Is a feed working | `list_sources` / `get_source_status`: `health` (`Healthy`, `Degraded` after 1-2 failed fetches in a row, `Failing` after 3 or more), `lastError` in plain words, `consecutiveFailures`, `lastSuccessAt`. Check it before building a slide on a source |
| Try settings before saving | `test_source_config` (`POST /v1/sources/test-connection`) with `{"adapterType": "RssFeed", "config": {...}}`. A failed test is a normal answer with `success: false` and the reason |
| Refresh a feed now | `fetch_source_now` (`POST /v1/sources/{id}/fetch`); it runs in the background, so read `get_source_status` after a few seconds. At most 10 fetch or test calls a minute |
| See what a feed holds | `get_source_items` (`GET /v1/sources/{id}/items?limit=`), newest first |
| Which fields it has | `get_source_fields` (`GET /v1/sources/{id}/fields`): `key`, `label` and a `sample` from its latest item; empty until it has fetched one |
| Headlines in the ticker | `update_slideshow` with `{"ticker": {"enabled": true, "sourceIds": ["..."]}}` |
| A slide from the source | `list_templates` (a weather source needs a weather template), then `add_dynamic_slide` with the `templateId` and the source's `sourceId`. A source of another type than the template needs is `ValidationFailed` on `sourceId`. Undo removes the slide and keeps the source |
| A weather alert timeline | `add_weather_alert_timeline` (`POST /v1/slideshows/{id}/slides/dynamic/weather-alert-timeline`) with a `WeatherAlert` source: 8 slides, 6 hours apart, one `undo` for all of them |
| Change a layout | `get_template`, `get_template_usage` (slides using it change too), then `update_template`. A built-in layout: `clone_template` first. `delete_template` is refused while slides use it |

A pulled source refreshes on its interval (weather every 15 minutes by default) and the slide
re-renders when the data changes.

### A menu, schedule or birthdays from a spreadsheet

When the person says the menu, prices, schedule or birthdays live in a spreadsheet, build on
that sheet instead of copying it into a slide: then they keep editing the sheet and the screen
follows.

1. **The link.** In Google Sheets: File, Share, Publish to web, the sheet's tab, format
   "Comma-separated values (.csv)", Publish, then copy the link. Any public https CSV link works
   too. A normal Google Sheets share or edit link is turned into the CSV link for them, but the sheet
   must still be published. Without a link, `csv` takes the CSV text itself (it then changes only when
   you send new text, but today's rows still change at midnight).
2. **The columns.** `layout` is `menu` (roles `Name`, `Description`, `Price`, `SoldOut`),
   `schedule` (`Time`, `Name`, `Detail`) or `birthdays` (`Name` and `Date`, both
   required, and `Detail`). The first row is the header. A header named like the role is found by itself; otherwise map it: `"columns": {"Name": "Réttur", "Price": "Verð"}`. A row is
   sold out when its sold-out cell has anything in it except no, false, 0 and similar;
   `"hideSoldOut": true` drops those rows instead of striking them through.
   **Only today's rows** (dish of the day, today's events, who is on duty): also map `Date` on a
   `menu` or `schedule`, for example `"Date": "Day"`. `"dateMatch"` is `exact` (the default, every
   date needs its year) or `yearly` (same day every year); birthdays are always yearly. When the
   dates are numbers such as 3/4/2026, ask whether the day or the month comes first and set
   `"dateOrder"` to `dmy` or `mdy`.
   **Birthdays are personal data:** a published sheet can be read by anyone with the link. Suggest
   leaving out the birth year, or sending the rows as `csv`. With the birth year, a big birthday
   (20, 30, 40 and so on) gets a cake; the age is not shown.
3. **Try it:** `test_source_config` with `{"adapterType": "Sheet", "config": {...}}`. It answers
   with the row count and the column headers, or says what is wrong (not published, no Name
   column, too big). Fix the config before saving.
4. **Save it:** `create_source` with `{"adapterType": "Sheet", "name": "Lunch menu", "config":
   {"url": "...", "layout": "menu", "heading": "Lunch"}, "fetchIntervalSeconds": 300}`
   (60 seconds or more).
5. **The slide:** `list_templates`, then `add_dynamic_slide` with the **Menu board**,
   **Schedule board** or **Birthday board** template, matching the layout, and the `sourceId`,
   then `preview_slide`.

A board shows up to 12 rows; on the free plan it shows the first 3, and the rest of the sheet is
left off the screen. Say so before building it for a longer menu on the free plan. Tell the person
that a change in the sheet reaches the screen at the next refresh, and that the screen keeps the
last good menu if the sheet becomes unreadable. A board of today's rows changes at midnight in the
workspace's time zone; on a day with no rows its slide is hidden, which is normal and not a fault.

Their own system can drive the same design instead: the **Menu board (live data)** template on a
push source takes the same fields (`heading`, then `i1Name`, `i1Price`, `i1Description`,
`i1SoldOut` up to `i12...`) through `push_data`, for "mark the soup sold out" without a sheet.

## 6. How often it reaches the screen

Every push is stored at once. What differs is the screen:

- **Video stream:** a changed payload is rendered at most about once a minute per slideshow, and
  that render has the newest data. Pushing more often than once a minute gains nothing.
- **HTML playback:** the live slide picks up each push without a render; only the slide appearing
  or hiding needs one. New workspaces choose the mode automatically (HTML unless a screen needs a
  video stream); leave `playbackMode` alone unless the person asks.

## 7. Plans

- **Every plan, the free plan too:** one live data slide, meaning one push source feeding one
  slide, with one push template designed in code (`html` + `css`). Or, instead, one spreadsheet
  source feeding one menu, schedule or birthday board that shows 3 rows; plans with live data slides show 12 rows
  and have no limit on spreadsheet sources.
- **Professional and above:** no limit on push sources, slides or templates.
- **Pulled sources, AI-designed templates (`prompt`), `overrideData`:** paid plans.
- Going past the allowance returns `EntitlementRequired` with an upgrade link. Say so up front
  rather than hitting it in front of the person.


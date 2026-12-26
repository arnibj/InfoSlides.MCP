# Live data: slides that update themselves

## Contents

1. Fixed or live? Decide first
2. Pushed data: the loop
3. Pulled sources, and templates and data fields set up in the web app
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
  conditions). Not on every plan.

A live slide that stops being fed goes stale. If nothing will reliably send updates, build a
fixed slide instead, and say why.

## 2. Pushed data: the loop

1. **Pick the template.** New live data templates are designed in the InfoSlides web app. `list_gallery` shows ready-made
   ones, or use the one the person built there; you need its `templateId`.
3. **Add it to a slideshow:** `add_dynamic_slide` (`POST /v1/slideshows/{id}/slides/dynamic`) with the `templateId`.
   The answer carries `sourceId` (where data goes). The system that will send the data needs a push key; push keys
   are created in the InfoSlides web app, never from here.
4. **Push data:** `push_data` (`POST /v1/sources/{sourceId}/data`) with a JSON object of the
   template's fields, the whole object each time. `?dryRun=true` checks without storing. The
   answer has `receivedAt`. `update_source` (`POST /v1/slides/{slideId}/source`) lands on the same
   source.
5. **Check it:** `get_source_status` (`GET /v1/sources/{sourceId}`) shows `lastReceivedAt`,
   `isShowingData` and `hideAfterMinutes` (for a fetched source such as RSS, `lastFetchedAt`); `preview_slide` shows the slide with the real values.
   Real values are often longer than the example: look before the person does.
6. **Play it:** `play_slideshow_find_device`, then the screen's `playerUrl`. A live data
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
The link is created in the InfoSlides web app: Sources, the source's Connect panel, "Create quick
update link". It cannot be created from here.

The worked example, a clinic queue board with its HTML, CSS and a curl push:
<https://infoslides.app/blog/agents-guide-to-the-infoslides-galaxy>.

## 3. Pulled sources, and templates and data fields set up in the web app

New live data templates and their data fields are designed in the InfoSlides web app. You work with what exists:
`list_templates` shows the templates, `list_sources` and `get_source_status` show the sources, `add_dynamic_slide`
puts a template on a slideshow, and `push_data` or `update_source` sends data.

Pulled sources (weather, news, a calendar) can be created from here. Read `get_tenant_info` first: a workspace on
the free plan has no pulled sources, only its one live source (push or spreadsheet).

| The person asks | Call |
| --- | --- |
| What can be pulled | `list_adapters` (`GET /v1/adapters`), with each adapter's `configFields` form |
| A new feed | `create_source` (`POST /v1/sources`) with `{"adapterType": "RssFeed", "name": "News", "config": {"feedUrl": "..."}}` |
| Weather for a place | `create_source` with `{"adapterType": "CurrentWeather", "name": "Akureyri weather", "config": {"latitude": 65.6835, "longitude": -18.1262, "locationName": "Akureyri"}}`. The place location is the `latitude` and `longitude` of the town or city the forecast is for, not where the person is. InfoSlides does not look up place names: use the coordinates you know for the named place, ask when the name could be several places ("Akureyri in Iceland?"), and always set `locationName`, the place name shown on the slide. Then the slide: the last row, then `preview_slide`. There are two weather slides with the same three config fields: `CurrentWeather` (the **Current weather** template: temperature, conditions, humidity and wind now) and `WeatherForecast` (the **Weather Forecast** template: a 3-day outlook in six 12-hour slots). "Right now" or "the temperature" is `CurrentWeather`; "forecast", "outlook", "the weekend" or "the next few days" is `WeatherForecast`. When the words leave it open ("the weather", "put weather on the screen"), ask: "The weather right now, or a 3-day outlook?" |
| Change it | `update_source_settings` (`PATCH /v1/sources/{id}`): `name`, `config`, `fetchIntervalSeconds`, `isEnabled` |
| A slide from the source | `list_templates` (a weather source needs a weather template), then `add_dynamic_slide` with the `templateId` and the source's `sourceId`. A source of another type than the template needs is `ValidationFailed` on `sourceId`. Undo removes the slide and keeps the source |

A source field that holds a secret, such as an API key, is refused from here with `Forbidden`, and so is a config change
to a source that already holds one: tell the person it is set in the InfoSlides web app. `config` replaces the whole
stored config, so send every field again, place location included.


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
3. **Save it:** `create_source` with `{"adapterType": "Sheet", "name": "Lunch menu", "config":
   {"url": "...", "layout": "menu", "heading": "Lunch"}}`. Then `get_source_status`: a sheet
   that is not published, has no Name column or is too big shows in `lastError`. Fix the config
   with `update_source_settings`.
4. **The slide:** `list_templates`, then `add_dynamic_slide` with the **Menu board**,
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
- **Pulled sources, AI-designed templates (`prompt`), `overrideData`:** not on every plan.
- Going past the allowance returns `EntitlementRequired`. Explain that a workspace admin can
  change the plan in InfoSlides account settings.


# UX: flows, wireframes and states

> **Owner:** `product-ux-specialist` - **AI-DLC:** Ideation 1.6 Rough Mockups (refined in Inception 2.5)
> **Status:** Rough mockups - proposed

## Primary journeys
```mermaid
flowchart LR
  A[/search/] -->|pick dates| B{rooms?}
  B -- none --> A
  B -- yes --> C[Room cards]
  C -->|Book| L{signed in?}
  L -- no --> LG[/login/] --> C
  L -- yes --> D[/booking/:id - Confirmed/]
  D -->|Edit dates| D
  D -->|Cancel| D2[Cancelled - read only]
  D -->|My bookings| G[/guest/:id/]
  G -->|open| D
```

## Wireframes (mobile, 360 px)
```
/search                       /booking/:id                  /guest/:id
+--------------------------+  +--------------------------+  +--------------------------+
| Grand Hotel      [Login] |  | < Back      Booking #123 |  | Hello, Dana       [Out]  |
|--------------------------|  |--------------------------|  |--------------------------|
| Check-in   [2027-01-10]  |  | (Confirmed)              |  | [Upcoming][Past][Cancel] |
| Check-out  [2027-01-13]  |  | Room 204 - Deluxe        |  | +----------------------+ |
| ! Check-out must be after|  | 10 Jan -> 13 Jan, 3 nts  |  | | Room 204 Deluxe      | |
|   check-in               |  | Total  $300              |  | | 10-13 Jan  $300  >   | |
| [ Search availability  ] |  |--------------------------|  | +----------------------+ |
|--------------------------|  | Edit dates               |  | +----------------------+ |
| 3 rooms available        |  | Check-in  [..] Out [..]  |  | | Room 101 Standard    | |
| +----------------------+ |  | [ Save changes ]         |  | | 02-04 Mar  $200  >   | |
| | 204  Deluxe   $300   | |  |                          |  | +----------------------+ |
| |            [ Book ]  | |  | [ Cancel booking ]       |  |  No bookings? [Search]  |
| +----------------------+ |  +--------------------------+  +--------------------------+
```
Tablet/desktop: search form becomes a single row; results a 2-3 column grid.

## State matrix
| View | Loading | Empty | Error | Success |
|------|---------|-------|-------|---------|
| Search results | 3 skeleton cards, button spinner | "No rooms for these dates - try other dates" | Inline banner + Retry; 400 maps to field errors; 429 "Too many searches, wait N s" | Room cards with total price |
| Booking details | Skeleton | - | 404 "Booking not found" page; 403 "Not your booking" | Details + actions |
| Edit / cancel | Button spinner, form disabled | - | 409 "Room no longer available for these dates" inline | Toast "Booking updated / cancelled" |
| Guest dashboard | Skeleton list | "No bookings yet" + Search CTA | Banner + Retry | Grouped list |

## Validation copy (mirrors API rules)
| Field | Rule | Message |
|-------|------|---------|
| Check-in | required, >= today | "Choose a check-in date from today onwards" |
| Check-out | required, > check-in, <= 30 nights | "Check-out must be after check-in" / "Stays are limited to 30 nights" |

## Accessibility & localisation
WCAG 2.2 AA: labels for every input, visible focus, errors linked with
`aria-describedby`, status messages in `aria-live="polite"`, 44 px touch
targets, contrast >= 4.5:1. All strings via i18n keys; logical CSS properties
so Hebrew RTL (F-60) is configuration only.

## Ant Design mapping (D-13, G2 2026-12-06)
The wireframes stay library-neutral; with Ant Design 6 ([ADR 0009](../../architecture/adr/0009-frontend-architecture.md)) they map to:
Skeleton (loading), Alert banner (errors + Retry), `message` (toasts),
two `DatePicker`s on phones / `RangePicker` from `md`, Card (room and booking items),
Tabs or Tag badges (guest dashboard groups), Modal confirm (cancel booking).
- **Contrast:** AntD's default primary `#1677ff` with white text is ~4.1:1 (fails
  4.5:1), so the brand `colorPrimary` token must be darker (e.g. `#0958d9`, ~6.2:1).
- **Touch targets:** `controlHeight` token set to 44 px.
- **Dates:** shown in the hotel's time zone; the API stores UTC (D-09).

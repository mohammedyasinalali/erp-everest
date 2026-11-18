# Data model

## Agents module

```
agents ─┬─< agent_documents >── stored_files
        │
        ├─< students ─< enrollments >── universities
        │                  │
        │                  ├─< installments ─< payment_receipts >── stored_files
        │                  │
        └──────────────────┴── commissions   (one per enrollment)
```

| Table | What it holds |
|---|---|
| `agents` | Agent contact details, status (`Active` / `Suspended`), contract start and end dates. |
| `agent_documents` | Official papers for an agent: agency contract, ID, commercial registration, bank details, payout receipts. |
| `universities` | Universities students are placed in. Names are unique. |
| `students` | Students. `agent_id` is the agent who brought them, or null if the student came directly. |
| `enrollments` | A student registered at a university (program, date). Installments and the commission belong to it. |
| `installments` | Tuition payments owed to the university: number (1, 2, 3…), amount, currency, due date. |
| `payment_receipts` | Bank receipts (ديكونت) the agent uploads for an installment: `Pending` → `Confirmed` or `Rejected` (with a reason). |
| `commissions` | What the company owes the agent for an enrollment: amount, currency, `Due` / `Paid` with paid date. |
| `stored_files` | Metadata for uploaded files (name, type, size ≤ 10 MB, storage key). The file itself is kept outside the database. |

### Installment status

The status isn't stored. It's worked out from the receipts and the date, so it never goes stale:

| Status | When |
|---|---|
| Confirmed (مؤكَّد) | Any receipt is confirmed |
| Pending review (بانتظار التأكيد) | The latest receipt is pending |
| Rejected (مرفوض) | The latest receipt was rejected; the agent uploads a new one |
| Awaiting receipt (ما انرفع) | Due date passed with no receipt |
| Upcoming (قادم) | Not due yet with no receipt |

### Rules enforced by the database

These hold even if application code has a bug or two requests race:

- An installment can have only one live receipt (pending or confirmed). Rejected receipts are kept as history.
- A rejected receipt must have a reason.
- A commission is `Paid` if and only if it has a paid date.
- One commission per enrollment, and installment numbers are unique within an enrollment.
- An agent, student or university that other records point to can't be deleted.
- A contract can't end before it starts.

### Money

Every amount is stored with its currency (`USD`, `EUR`, `TRY`) as `numeric(18,2)` plus a 3-letter code. Amounts in different currencies are never added together.

### Open questions

- **Commission calculation.** For now staff enter the commission amount for each enrollment. Once the rule is known (fixed per student, % of tuition, or per university), it can be calculated automatically.
- **Users and permissions.** There are no user accounts yet. When login is added, agents will be linked to a user account, and receipt reviews will record which staff member reviewed them.

# AI usage

An AI coding assistant (chat/agent style, working directly in the repository) was used for this project. All output was
reviewed, built, and tested by running it; the design decisions in `DECISIONS.md` are the ones the code actually implements.

## Where AI was used

| Area                                   | What the AI did                                                                                       |
|----------------------------------------|-------------------------------------------------------------------------------------------------------|
| Reading the brief                      | Extracted the assignment PDF to text and listed every requirement as a checklist.                     |
| Backend (`backend/src`)                | Drafted the schema, the discount/allocation maths, the payment/reversal transactions, reports, API.   |
| Backend tests (`backend/tests`)        | Wrote unit tests and the PostgreSQL integration/concurrency tests.                                    |
| Frontend (`frontend/src`)              | Built the React pages, API client, design system (CSS) and the unit tests for the pure helpers.       |
| Load test, Docker files, documentation | Drafted `loadtest/load-test.mjs`, Dockerfiles, `docker-compose.yml`, README and DECISIONS.            |

## Where the AI got it wrong, and how it was caught

1. **Garbled PDF text.** The first text extraction of the (Bangla) brief silently dropped every Bangla character because of the
   console encoding, which would have hidden most of the rules. Noticed from the gaps in the output; re-extracted as UTF-8 and read the full text.
2. **Nullable value tuples with Dapper.** The first version of the reversal code mapped query results to nullable `ValueTuple`s,
   which Dapper does not map reliably. Caught on review before running; replaced with small typed row classes.
3. **A broken edit.** A scripted edit that added extra data to the "amount exceeds due" error left a statement unterminated.
   Caught immediately by the compiler (the build failed), then fixed.
4. **Listener registered during render.** The first Setup page registered a `window` event listener in the render body (leaks and
   double-registers under React StrictMode). Caught on re-reading the component; replaced with a plain callback prop.
5. **A type-cast hack.** To refresh a stale due figure the payment form first called a callback with `undefined as unknown as Payment`.
   Replaced with a dedicated `onStale` callback.
6. **Over-claiming risk.** The AI initially described behaviour that had not been executed. It was corrected by actually running it:
   the integration suite (68 tests including the concurrency cases), the load test (`loadtest/`), a two-instance run, and a manual pass
   through the UI (double-click on "Collect payment", amount above due, server stopped). The Docker files are the one thing that could not be run on the
   development machine and are documented as such.

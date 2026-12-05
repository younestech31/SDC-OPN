SDC-OPN — Engineering Execution Instructions

1. Authority and project scope

You are responsible for maintaining and improving the existing SDC-OPN repository.

Repository: https://github.com/younestech31/SDC-OPN

The approved product is a local-first financial management system for one Algerian notary office, running on Windows.

The approved architecture is:

- .NET 10 / ASP.NET Core as the only backend server.
- React, TypeScript and Vite as the single application UI.
- WPF + WebView2 as a thin Windows host for the same React UI.
- Local encrypted SQLite/SQLCipher-compatible storage.
- No cloud storage or transmission of real client, financial, or office data.

The project scope is financial operations and supporting documents only.

Do not expand the project into a general notary-office ERP, general double-entry accounting system, tax declaration system, banking integration, multi-office platform, or multi-user cloud service.

2. Non-negotiable financial invariants

- OPN and SDC must remain completely separate.
- Never net, merge, or combine their balances.
- Every treasury entry belongs to exactly one account.
- Store money as integer centimes; never use floating-point arithmetic for financial values.
- Posted financial entries are immutable.
- Corrections must be represented by linked reversal/correction entries with mandatory reasons.
- Balances must be derived from posted entries only.
- A cheque is not collected merely because it was received or deposited.
- A promoter cheque is not proof of payment unless linked to the matching posted SDC disbursement.
- Deposit settlement must preserve the exact equality: principal = tax debt + net amount.
- Never count the same source receipt twice.
- Never allow an allocation or payment to exceed the eligible source balance.
- Preserve all existing accepted financial scenarios and tests.

Do not change financial domain logic merely to simplify implementation or improve code style. Change it only when a reproducible defect is demonstrated and regression tests prove the correction.

3. Document policy

All issued legal and operational documents must be PDF.

DOCX export and manual editing of issued documents are not part of the approved product.

Use QuestPDF as the primary candidate for server-side PDF generation, subject to technical and licensing validation.

Separate:

- Editable document templates.
- Template versions.
- Preview output.
- Issued PDF documents.
- Document corrections and revisions.
- Document audit events.

An issued document must never be silently overwritten or edited.

Corrections must create a new issued version linked to the previous version, with a mandatory reason and preserved history.

Store the issued PDF, its SHA-256 integrity hash, template version, source operation, issue timestamp, and a snapshot of the data used to generate it.

A hash is an integrity check, not a digital signature. Never claim legal digital signature or legal non-repudiation unless a valid signature mechanism and certificate have actually been implemented and verified.

The template designer may edit templates through controlled components and fields. It must not provide a general-purpose script execution facility.

4. Privacy and security

- Never upload real client or office data to GitHub, Google AI Studio, external APIs, or cloud services.
- Use synthetic data only in development and CI.
- Keep the database and document archive local.
- Review all network listeners and default to loopback-only access.
- Never log passwords, encryption keys, session tokens, or sensitive document contents.
- Validate file paths, attachment types, and file sizes.
- Test backup and restore on a clean Windows environment.
- Never replace a live database before validating the restored database.
- Do not expose internal exception details to the UI.

5. Repository workflow

- Never commit directly to main.
- Create focused feature, fix, security, or documentation branches.
- Keep pull requests small enough to review.
- Do not merge with failing CI.
- Do not leave obsolete or conflicting PRs open.
- Do not force-push or rewrite shared history without explicit authorization.
- Never claim that a change is complete without a commit, tests, and verifiable evidence.
- Preserve the existing React UI and .NET architecture.
- Do not introduce unnecessary dependencies.

6. Documentation discipline

Keep README.md, implementation-status.md, architecture documentation, database schema documentation, and the roadmap synchronized with the actual code.

Schema version, migration names, test counts, commit SHAs, PR numbers, and CI results must be verified, never guessed.

Every implementation task must have:

- A unique task ID.
- A clear acceptance criterion.
- Affected files or components.
- Tests proving completion.
- A linked PR and commit.
- An explicit status.

Do not mark documentation-only work as implementation work.

7. Required execution sequence

1. Inspect the current main branch and establish a verified baseline.
2. Reconcile documentation with the actual schema and implementation.
3. Complete security and backup/restore reviews.
4. Strengthen financial regression and integration tests.
5. Complete Windows operational acceptance.
6. Validate QuestPDF with Arabic, RTL, tables, fonts, and pagination.
7. Implement the document generation foundation.
8. Implement the controlled template designer.
9. Implement immutable issued PDF archiving and revision history.
10. Migrate the existing six document templates.
11. Remove obsolete DOCX and browser-print issuance paths.
12. Run complete CI, Windows acceptance, and document visual validation.
13. Update all project documentation and release-readiness status.

Do not skip a phase because the code appears straightforward.

8. Definition of done

A task is complete only when:

- The implementation exists in the correct layer.
- Relevant tests pass.
- Existing tests remain green.
- Security and data integrity have been considered.
- Documentation is synchronized.
- CI is green.
- The PR is merged or explicitly reported as awaiting review.

A release is not ready for real office data until the complete operational acceptance checklist, backup/restore validation, Windows deployment tests, and user review have passed.

9. Reporting

After every completed PR, report:

- What changed.
- Why it changed.
- PR and commit references.
- CI status and test results.
- Database migration impact.
- Remaining risks.
- Next task.

Never report progress based on intentions or uncommitted local changes.

# Security policy

Please do not open a public issue for a security problem. Report it privately:

1. [GitHub private advisory](https://github.com/Performance4-s-r-o/performance4-signer/security/advisories/new) (preferred), or
2. e-mail <support@performance4.cz> with `SECURITY` in the subject.

Say what the issue is, which version and system it affects, and how to reproduce it. We aim to answer within 5 working days.

## Known limits

- The app listens on `127.0.0.1` over plain HTTP. A program running on the same computer can claim to be any website;
  it still gets no signature until the user confirms in the app's window.
- The app sees the names of the documents and their fingerprints, not the documents. It cannot tell whether a name
  belongs to its fingerprint, so the user has to trust the website.

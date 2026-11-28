# Security automation

Security checks run on main pushes, pull requests, weekly and manually.
NuGet audits direct and transitive dependencies; high and critical findings and audit-source failures block the job. npm audits the locked dependency tree including development dependencies, with a high severity gate.
Gitleaks scans all reachable fetched history with redacted output. Do not publish raw secrets; rotate any exposed credential before considering history cleanup. No blanket exclusions are configured.
CodeQL analyzes C# and JavaScript/TypeScript and uploads findings to GitHub code scanning. Successful analysis alone does not imply zero findings. Review alerts and configure code scanning merge protection separately.
Dependabot checks NuGet, npm and GitHub Actions weekly.
Repository administrators must require the security jobs and build/test jobs in branch protection or rulesets; workflow failure alone does not prevent merges. Review findings before deployment. First successful execution and alert triage remain acceptance criteria.

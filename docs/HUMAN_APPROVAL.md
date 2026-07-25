# Human approval

`IApprovalProvider` receives execution, action, reason, risk and a redacted payload summary. The runtime requires approval for mutating and critical tools. The sample includes a timeout-aware console implementation; tests can use `DeterministicApprovalProvider`.

Approval is a policy decision, not authentication. Hosts must bind decisions to authenticated principals and retain their own audit record.

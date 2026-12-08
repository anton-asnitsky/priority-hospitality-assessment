# F-47 (threat model T-55): prints every rendered workload whose pod template is not hardened (no token, non-root,
# RuntimeDefault seccomp; read-only root, no privilege escalation, no capabilities in every container).
# Input: the rendered manifests as JSON documents (yq -o=json), slurped with jq -s.
[.[] | select(. != null)
 | select(.kind == "Deployment" or .kind == "StatefulSet" or .kind == "Job")
 | .spec.template.spec as $s
 | select(($s.automountServiceAccountToken != false)
     or ($s.securityContext.runAsNonRoot != true)
     or ($s.securityContext.seccompProfile.type != "RuntimeDefault")
     or ([$s.containers[] | select(.securityContext.readOnlyRootFilesystem != true
            or .securityContext.allowPrivilegeEscalation != false
            or .securityContext.capabilities.drop != ["ALL"])] | length > 0))
 | .kind + "/" + .metadata.name] | .[]

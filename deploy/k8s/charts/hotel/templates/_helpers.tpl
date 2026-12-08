{{- define "hotel.labels" -}}
app.kubernetes.io/name: {{ .name }}
app.kubernetes.io/part-of: grand-hotel
app.kubernetes.io/managed-by: Helm
hotel.io/zone: {{ .zone }}
{{- end }}

{{- define "hotel.image" -}}
{{ .root.Values.image.registry }}/{{ .name }}:{{ .root.Values.image.tag }}
{{- end }}

{{- /* Pod Security `restricted` (ADR 0020 section 5): non-root, no token, RuntimeDefault seccomp. */}}
{{- define "hotel.podSecurity" -}}
automountServiceAccountToken: false
enableServiceLinks: false
securityContext:
  runAsNonRoot: true
  runAsUser: {{ .uid }}
  runAsGroup: {{ .uid }}
  seccompProfile:
    type: RuntimeDefault
{{- end }}

{{- define "hotel.containerSecurity" -}}
securityContext:
  allowPrivilegeEscalation: false
  readOnlyRootFilesystem: true
  capabilities:
    drop: [ALL]
{{- end }}

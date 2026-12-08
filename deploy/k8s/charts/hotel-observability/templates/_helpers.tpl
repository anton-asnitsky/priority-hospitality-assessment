{{- define "hotel-observability.labels" -}}
app.kubernetes.io/name: {{ .name }}
app.kubernetes.io/part-of: grand-hotel
app.kubernetes.io/component: observability
hotel.io/zone: observability
{{- end }}

{{- /* Pod Security `restricted` (ADR 0020 section 5), like the application pods. */}}
{{- define "hotel-observability.podSecurity" -}}
automountServiceAccountToken: false
enableServiceLinks: false
securityContext:
  runAsNonRoot: true
  runAsUser: {{ .uid }}
  runAsGroup: {{ .gid }}
  seccompProfile:
    type: RuntimeDefault
{{- end }}

{{- define "hotel-observability.containerSecurity" -}}
securityContext:
  allowPrivilegeEscalation: false
  readOnlyRootFilesystem: true
  capabilities:
    drop: [ALL]
{{- end }}

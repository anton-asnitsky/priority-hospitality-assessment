{{- define "hotel-data.labels" -}}
app.kubernetes.io/name: {{ .name }}
app.kubernetes.io/part-of: grand-hotel
app.kubernetes.io/component: data
hotel.io/zone: internal
{{- end }}

{{- define "hotel-data.selector" -}}
app.kubernetes.io/name: {{ . }}
{{- end }}

{{- /* Pod-level hardening (ADR 0020 section 5): the namespace enforces baseline, but every store meets restricted. */}}
{{- define "hotel-data.podSecurity" -}}
automountServiceAccountToken: false
enableServiceLinks: false
securityContext:
  runAsNonRoot: true
  runAsUser: {{ .uid }}
  runAsGroup: {{ .gid }}
  {{- if ne (toString .fsGroup) "false" }}
  fsGroup: {{ .gid }}
  {{- end }}
  seccompProfile:
    type: RuntimeDefault
{{- end }}

{{- define "hotel-data.containerSecurity" -}}
securityContext:
  allowPrivilegeEscalation: false
  readOnlyRootFilesystem: true
  capabilities:
    drop: [ALL]
{{- end }}

{{- define "hotel-data.serviceAccount" -}}
apiVersion: v1
kind: ServiceAccount
metadata:
  name: {{ . }}
  labels:
    app.kubernetes.io/name: {{ . }}
    app.kubernetes.io/part-of: grand-hotel
automountServiceAccountToken: false
{{- end }}

{{- define "hotel-network.labels" -}}
app.kubernetes.io/part-of: grand-hotel
app.kubernetes.io/managed-by: {{ .Release.Service }}
helm.sh/chart: {{ .Chart.Name }}-{{ .Chart.Version }}
{{- end }}

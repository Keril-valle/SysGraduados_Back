# Acceso a la importación y revisión

## MODIFIED Requirements

### Requirement: Consulta y corrección

La API SHALL reservar al rol Admin la carga del libro, el resumen del lote, la descarga de incidencias, la consulta de candidatas y la revisión de duplicados. La decisión de revisión debe identificar al administrador autenticado.

#### Scenario: Consulta y corrección

- **WHEN** Admin carga un libro corregido tras un rechazo
- **THEN** puede consultar el resultado del nuevo lote y reconciliar sus totales sin duplicar las titulaciones ya confirmadas.

#### Scenario: Identidad en la revisión

- **WHEN** Admin vincula o autoriza una titulación con justificación
- **THEN** la revisión registra la identidad de su sesión y conserva la decisión, la fecha y el vínculo al lote.

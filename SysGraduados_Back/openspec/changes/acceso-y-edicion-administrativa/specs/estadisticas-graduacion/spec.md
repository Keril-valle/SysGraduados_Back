# Acceso a la conciliación

## MODIFIED Requirements

### Requirement: Conciliación de un lote

La API SHALL permitir al administrador autenticado comparar filas originales por año y grado, rechazos, eventos vigentes distintos vinculados al lote y referencia agregada del ODS.

#### Scenario: Cobertura de la referencia

- **WHEN** un grupo solo existe en el ODS o carece de referencia
- **THEN** el informe conserva el grupo y distingue falta de referencia de un cero documentado.

#### Scenario: Acceso interno

- **WHEN** se consulta la conciliación sin sesión administrativa
- **THEN** la API devuelve 401 al visitante o 403 a una identidad autenticada sin rol Admin.

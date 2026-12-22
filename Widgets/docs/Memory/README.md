# Memoria

Muestra el porcentaje de memoria física del sistema en uso. El detalle incluye la memoria usada, la disponible y la capacidad física total en GiB.

En la **Biblioteca de widgets**, abre el engranaje de **Memoria** para cambiar **Actualizar cada**. El intervalo inicial es de 1 segundo y admite de 1 a 60 segundos.

El widget consulta las estadísticas locales de memoria de Windows. Si el sistema no devuelve una lectura válida, muestra `—` y explica el estado en el detalle.

**Identificador** `memory` · [Código fuente](../../Memory.cs)

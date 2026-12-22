# Actividad del disco

Muestra el porcentaje de tiempo activo del disco físico con mayor actividad. También presenta las tasas de lectura y escritura cuando los contadores de Windows ofrecen esos datos. Estas tasas reflejan el conjunto de discos medidos y se obtienen del contador total cuando está disponible.

Abre el engranaje de **Actividad del disco** en la **Biblioteca de widgets** para cambiar **Actualizar cada**. El intervalo inicial es de 2 segundos y admite de 1 a 60 segundos.

Las mediciones provienen de los contadores de rendimiento de discos físicos de Windows. Si no hay una muestra de actividad válida, la ficha muestra `—`.

**Identificador** `disk-activity` · [Código fuente](../../DiskActivity.cs)

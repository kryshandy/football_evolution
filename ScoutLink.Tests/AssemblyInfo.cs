using Xunit;

// Le routeur possède un dépôt statique : les tests ne doivent pas s'exécuter en parallèle.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

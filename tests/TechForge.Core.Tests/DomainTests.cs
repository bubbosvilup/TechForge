using TechForge.Core;
using Xunit;
namespace TechForge.Core.Tests;
public sealed class DomainTests
{
 [Fact] public void CasesHaveIndependentIdentitiesAndCollections()
 {
  var first = new RepairCase(); var second = new RepairCase();
  first.Messages.Add(new ChatMessage { RepairCaseId = first.Id, Content = "Observation" });
  Assert.NotEqual(Guid.Empty, first.Id); Assert.NotEqual(first.Id, second.Id);
  Assert.Empty(second.Messages); Assert.Equal(TimeSpan.Zero, first.CreatedAtUtc.Offset);
 }
 [Fact] public void CompletionAndReopeningMaintainHistory()
 {
  var item = new RepairCase(); item.ChangeStatus(RepairStatus.Completed);
  Assert.NotNull(item.CompletedAtUtc); Assert.Single(item.Events);
  Assert.Equal(item.Id, item.Events[0].RepairCaseId);
  item.ChangeStatus(RepairStatus.Completed); Assert.Single(item.Events);
  item.ChangeStatus(RepairStatus.Diagnosing); Assert.Null(item.CompletedAtUtc); Assert.Equal(2, item.Events.Count);
 }
 [Fact] public void ArchivingPreservesCompletionTimestamp()
 {
  var item = new RepairCase(); item.ChangeStatus(RepairStatus.Completed); var completed = item.CompletedAtUtc;
  item.ChangeStatus(RepairStatus.Archived); Assert.Equal(completed, item.CompletedAtUtc);
 }
 [Fact] public void EvidenceDefaultsDoNotPromoteObservationsToFacts()
 {
  Assert.Equal(EvidenceKind.UnverifiedObservation, new ChatMessage().Evidence);
  Assert.Equal(EvidenceKind.UnverifiedObservation, new HardwareComponent().Evidence);
  Assert.Equal(EvidenceKind.SuspectedDiagnosis, new DiagnosticHypothesis().Evidence);
  Assert.Equal(DiagnosticResult.NotRun, new DiagnosticTest().Result);
 }
}

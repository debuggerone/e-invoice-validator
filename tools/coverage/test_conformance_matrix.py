import json,tempfile,unittest
from pathlib import Path
from unittest.mock import patch
import conformance_matrix as matrix
class MatrixEvidence(unittest.TestCase):
 def test_native_verification_requires_exact_rule_and_matching_fixture(self):
  var=Path(__file__).resolve().parents[2]/'var';var.mkdir(exist_ok=True)
  with tempfile.TemporaryDirectory(dir=var) as td:
   root=Path(td)
   for standard in matrix.STANDARDS:
    folder=root/standard; (folder/'corpus').mkdir(parents=True)
    fixture={'path':'xml/a.xml','sha256':'a'*64,'severity':None,'expected_stage':'schematron'}
    negative={'path':'xml/b.xml','sha256':'b'*64,'severity':'error','expected_stage':'schematron'}
    rule={'id':'BR-01','status':'candidate_pair','positive':[fixture],'negative':[negative]}
    profile={'profile':'p','syntax':'invoice','document_identifier':'profile-id','rules':[rule]}
    (folder/'corpus'/'manifest.json').write_text(json.dumps({'profiles':[profile]}))
    observations=[{'field':'positive','sha256':'a'*64,'Complete':True,'IsValid':True,'profile':'profile-id'}, {'field':'negative','sha256':'b'*64,'Complete':True,'diagnostics':[{'Stage':'schematron','Rule':'BR-01','Severity':'error'}]}]
    (folder/'corpus-replay.json').write_text(json.dumps({'results':[{'profile':'p','rule':'BR-01','status':'candidate_pair','matched':True,'positiveWithoutDiagnostic':True,'negativeDiagnostic':True,'observations':observations}]}))
   with patch.object(matrix.subprocess,'run'):
    ref=root/'references';cen=ref/'cen-official-rule-comparison';kosit=ref/'kosit-reference-comparison';cen.mkdir(parents=True);kosit.mkdir()
    (cen/'comparison.json').write_text(json.dumps({'cases':[{}],'caseCount':1,'mismatchCount':0,'executionErrors':{}}))
    (kosit/'comparison.json').write_text(json.dumps([{'match':True}]))
    output=matrix.build(root,'owner/repo','123','abc',ref)
    self.assertEqual(output['status_counts']['verified'],4)
    self.assertEqual([x['mismatches'] for x in output['reference_evidence']],[0,0])
    replay=root/'peppol'/'corpus-replay.json';data=json.loads(replay.read_text());data['results'][0]['observations'][1]['diagnostics'][0]['Rule']='OTHER'
    data['results'][0]['positiveEvidence']={'kind':'complete-valid-positive','documentSha256':'a'*64,'profile':'profile-id','complete':True}
    data['results'][0]['negativeEvidence']={'kind':'complete-rule-diagnostic','documentSha256':'b'*64,'profile':'profile-id','rule':'BR-01','severity':'error','complete':True}
    replay.write_text(json.dumps(data))
    output=matrix.build(root,'owner/repo','123','abc')
    self.assertEqual(output['status_counts']['verified'],4)
    self.assertEqual(output['status_counts']['replay_matched'],0)
    row=next(p for p in output['profiles'] if p['standard']=='peppol')['rules'][0]
    self.assertEqual(row['native_replay']['scope'],'native_replay_report')
    self.assertEqual(len(row['native_replay']['report_sha256']),64)
    row=data['results'][0]
    row['positiveEvidence']=None
    row['reusedPositive']={'documentSha256':'c'*64,'stylesheetSha256':'d'*64,'activePattern':'ordinal:1','firedRuleContext':'/Invoice'}
    row['negativeEvidence']={'kind':'direct-probe','documentSha256':'b'*64,'rule':'BR-01','severity':'error',
                             'probe':{'kind':'original-rule-after-pipeline-stop','stylesheetSha256':'e'*64,'stoppedAt':'xsd','complete':False}}
    replay.write_text(json.dumps(data))
    output=matrix.build(root,'owner/repo','123','abc')
    proof=next(p for p in output['profiles'] if p['standard']=='peppol')['rules'][0]['native_replay']
    self.assertEqual(proof['positive_evidence']['documentSha256'],'c'*64)
    self.assertEqual(proof['negative_evidence']['probe']['stoppedAt'],'xsd')
    row['negativeEvidence']['documentSha256']='f'*64;replay.write_text(json.dumps(data))
    output=matrix.build(root,'owner/repo','123','abc')
    self.assertEqual(output['status_counts']['unresolved'],1)
    row['negativeEvidence']['documentSha256']='b'*64
    data['results'][0]['negativeEvidence']['rule']='OTHER';replay.write_text(json.dumps(data))
    output=matrix.build(root,'owner/repo','123','abc')
    self.assertEqual(output['status_counts']['unresolved'],1)
    data['results'][0]['negativeEvidence']['rule']='BR-01'
    data['results'][0]['negativeDiagnostic']=False;replay.write_text(json.dumps(data))
    with self.assertRaisesRegex(ValueError,'Inconsistent successful replay'):
     matrix.build(root,'owner/repo','123','abc')
    data['results'][0]['matched']=False;replay.write_text(json.dumps(data))
    output=matrix.build(root,'owner/repo','123','abc')
    self.assertEqual(output['status_counts']['unresolved'],1)
if __name__=='__main__':unittest.main()

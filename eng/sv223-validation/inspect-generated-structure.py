#!/usr/bin/env python3
from collections import Counter
import hashlib
import json
import os
import re
import stat
import subprocess
import sys
from pathlib import Path, PurePosixPath
from xml.parsers import expat

sys.dont_write_bytecode = True
BASE = "aeb0fbf5e0e18fbae7230a4aaf49833138dcdd1c"
BASE_TREE = "81d4d3dcf0c1390a1dbf73f7a408372f73af070f"
TL = "fb42b4e9394d131dad67713746e15cb743c6725f"
TL_TREE = "4f51581e40a2e1433ed3ad2a577550fa7d6207b9"
OLD_HEAD = "6876f7b4b128e25d999f7ace35d2af58f201a3b1"
OLD_TREE = "501ca08d475f12214e8d64051ba48925a0dad9f6"
OLD_ANCHOR = 1798679050
OLD_ROOT = Path("/home/i/.cache/sv223-cost-52875578766-1")
OLD_RECEIPT = "a553546e2862cf85048980bda123cad74d148bbc0af8f03b55021d08701feb5e"
OLD_BASELINE = "c0c4c75952e36f16dcba3b7a1c10af38e6449fb60224f341e0f3faf616a2b983"
OLD_ARCHIVE = "9b6081c0e44e00b01ad1f60de46ef059c8d700c5ea49ba1e959ff9dd49f59fd5"
OLD_POST_MANIFEST = "84f56c2014a26891b17c1d3ae12ac50648908a23db577cdb5bf0beee915987f3"
OLD_POST_DIFF = "44ce022e55d59009e3e16118f975584301477cd8805e35adacc36d6849257ee7"
PROOF_BRANCH = "refs/heads/dot/sv223-generated-structure-proof"
WORKFLOW = ".github/workflows/sv223-generated-structure-proof.yml"
SCRIPT = "eng/sv223-validation/inspect-generated-structure.py"
PACKAGES = {"com.sv.columns": ("stock", "packages/com.sv.columns", 82),
            "com.sv.columns.entities": ("stock", "packages/com.sv.columns.entities", 145),
            "com.tl.unity": ("tl", "unity/com.tl.unity", 1041)}
MAPPING = json.loads(r'''[{"package":"com.sv.columns","asmdef":"Sv.Columns.Unity.Tests/Sv.Columns.Unity.Tests.asmdef","assembly":"Sv.Columns.Unity.Tests","asmdef_git":"e9a2b9db333d959beaaf883a14c09501dd22d0d5","project":{"path":"Sv.Columns.Unity.Tests/Sv.Columns.Unity.Tests.gen.csproj","bytes":2275,"sha":"8a4dd6a82256f1263868d75b8349e6469907933a9b7b3a43ce7a208bf571d60d"},"props":null},{"package":"com.sv.columns","asmdef":"Sv.Columns.Unity/Sv.Columns.Unity.asmdef","assembly":"Sv.Columns.Unity","asmdef_git":"25f07b698a17f6b75f4c8e818edce7452e6f9bf8","project":{"path":"Sv.Columns.Unity/Sv.Columns.Unity.gen.csproj","bytes":2109,"sha":"868c791837085c0401edb7fbbea315007f1792e2b820a1ffac5d1bda66db0957"},"props":null},{"package":"com.sv.columns","asmdef":"Sv.Columns/Sv.Columns.asmdef","assembly":"Sv.Columns","asmdef_git":"4c7e95b061c26e4b72bf8533e2490d20f56c4390","project":{"path":"Sv.Columns/Sv.Columns.gen.csproj","bytes":1823,"sha":"b6bc6c3b3d18308bafdffe1df858f7f7005a98f7364628d60746815d7cd8c7f6"},"props":null},{"package":"com.sv.columns.entities","asmdef":"Sv.Columns.Entities.Authoring/Sv.Columns.Entities.Authoring.asmdef","assembly":"Sv.Columns.Entities.Authoring","asmdef_git":"4f9ac051440c2d6642db0c86acacccaa59bfda8a","project":{"path":"Sv.Columns.Entities.Authoring/Sv.Columns.Entities.Authoring.gen.csproj","bytes":2883,"sha":"4e3978e805018534f768a4c6b385f8c8c00ac4b21f6036db74e651b672720691"},"props":{"path":"Sv.Columns.Entities.Authoring/Sv.Columns.Entities.Authoring.Analyzers.gen.props","bytes":1531,"sha":"b5c13fb3b3db00af5bfcc0290fe0ca07f6e6d737967fc247c5e13ef057e1ca7f"}},{"package":"com.sv.columns.entities","asmdef":"Sv.Columns.Entities.Editor.Studio/Sv.Columns.Entities.Editor.Studio.asmdef","assembly":"Sv.Columns.Entities.Editor.Studio","asmdef_git":"2d2bf2e3527e41dba6cae43e1a4afe7903539170","project":{"path":"Sv.Columns.Entities.Editor.Studio/Sv.Columns.Entities.Editor.Studio.gen.csproj","bytes":3079,"sha":"3784df81009d798d2fef72ee7423d3ee425c6183bc6442219b24a7b9c8261645"},"props":{"path":"Sv.Columns.Entities.Editor.Studio/Sv.Columns.Entities.Editor.Studio.Analyzers.gen.props","bytes":1535,"sha":"1d456ca4e2a213036d366ea7d6355f705c977a855beb905b698ccdd40718d59a"}},{"package":"com.sv.columns.entities","asmdef":"Sv.Columns.Entities.Editor/Sv.Columns.Entities.Editor.asmdef","assembly":"Sv.Columns.Entities.Editor","asmdef_git":"8c9cdb6cea75e4bdaa215216968b6d47eeeeecb2","project":{"path":"Sv.Columns.Entities.Editor/Sv.Columns.Entities.Editor.gen.csproj","bytes":3019,"sha":"15f09c614257e3ec3a986988be16b6d8556a1962427f8eb6b42f3fec127685ed"},"props":{"path":"Sv.Columns.Entities.Editor/Sv.Columns.Entities.Editor.Analyzers.gen.props","bytes":1528,"sha":"7490280e328dcdc9cc0324f930dc79e8de8013f5302c46b12d4de98076c7fffd"}},{"package":"com.sv.columns.entities","asmdef":"Sv.Columns.Entities.TestGlue/Sv.Columns.Entities.TestGlue.asmdef","assembly":"Sv.Columns.Entities.TestGlue","asmdef_git":"7034e623f7dcde0b9f305e43eeda71e9affe1945","project":{"path":"Sv.Columns.Entities.TestGlue/Sv.Columns.Entities.TestGlue.gen.csproj","bytes":3604,"sha":"d2d1faf02707d6e966b3f5dde227c691e6b6502b731289ab8c3f5372633ba944"},"props":{"path":"Sv.Columns.Entities.TestGlue/Sv.Columns.Entities.TestGlue.Analyzers.gen.props","bytes":1530,"sha":"9bae0a74ab65848ffc13a3756764dbb0fde3a11217586e8131a6c75c68a9b11d"}},{"package":"com.sv.columns.entities","asmdef":"Sv.Columns.Entities.TestHud/Sv.Columns.Entities.TestHud.asmdef","assembly":"Sv.Columns.Entities.TestHud","asmdef_git":"b7e2c34ba5531925808b47d3c47cdf076a444eab","project":{"path":"Sv.Columns.Entities.TestHud/Sv.Columns.Entities.TestHud.gen.csproj","bytes":3601,"sha":"b40c6a6f0e9c63e25f2e01192a1655d4d09fe573cb325a9077a74ee210852d81"},"props":{"path":"Sv.Columns.Entities.TestHud/Sv.Columns.Entities.TestHud.Analyzers.gen.props","bytes":1529,"sha":"77777406da37d4e6b7c56b43e34a357ff8e1a53a6d62cc66b4bfec7a0ba64720"}},{"package":"com.sv.columns.entities","asmdef":"Sv.Columns.Entities.Tests/Sv.Columns.Entities.Tests.asmdef","assembly":"Sv.Columns.Entities.Tests","asmdef_git":"1aa373901bfdb502d578bcb36462d225018cd169","project":{"path":"Sv.Columns.Entities.Tests/Sv.Columns.Entities.Tests.gen.csproj","bytes":3516,"sha":"4dd56fb5e1c41cbeff2015ac533be71240ab48eae9d3eefe313471019326d2db"},"props":{"path":"Sv.Columns.Entities.Tests/Sv.Columns.Entities.Tests.Analyzers.gen.props","bytes":1527,"sha":"a5b3bc054d0a64121cab5b03a462048e3ff315dc2b397172f9f0997b8ee3d4a6"}},{"package":"com.sv.columns.entities","asmdef":"Sv.Columns.Entities.Tl.Editor/Sv.Columns.Entities.Tl.Editor.asmdef","assembly":"Sv.Columns.Entities.Tl.Editor","asmdef_git":"836453b85452653bd9a4267596465583c6ec0c69","project":{"path":"Sv.Columns.Entities.Tl.Editor/Sv.Columns.Entities.Tl.Editor.gen.csproj","bytes":3825,"sha":"8784f817f2ddbe8fd1887f1db3a3ef0cd09ebdfaf482df141d80db664d7a5069"},"props":{"path":"Sv.Columns.Entities.Tl.Editor/Sv.Columns.Entities.Tl.Editor.Analyzers.gen.props","bytes":1646,"sha":"fcd3e8655e17abc44e511993dc6d6fa193bb89de6aacc85e5284758980491d1e"}},{"package":"com.sv.columns.entities","asmdef":"Sv.Columns.Entities.Tl/Sv.Columns.Entities.Tl.asmdef","assembly":"Sv.Columns.Entities.Tl","asmdef_git":"54da4c89181c003158a6b99c433134f27d1fbe1d","project":{"path":"Sv.Columns.Entities.Tl/Sv.Columns.Entities.Tl.gen.csproj","bytes":3376,"sha":"cb29f2449f4c9eca0e88536ee4ca2e250547a9f6667b1791f89a2aa57f37ece7"},"props":{"path":"Sv.Columns.Entities.Tl/Sv.Columns.Entities.Tl.Analyzers.gen.props","bytes":1639,"sha":"fc5e91d83b735e40ade86c393409f4a9a1b10e4e6bb95c9de3d19383ddbcce7f"}},{"package":"com.sv.columns.entities","asmdef":"Sv.Columns.Entities.TlTestGlue/Sv.Columns.Entities.TlTestGlue.asmdef","assembly":"Sv.Columns.Entities.TlTestGlue","asmdef_git":"11f7c9d461077e7297ec8694a9d929c98107d90a","project":{"path":"Sv.Columns.Entities.TlTestGlue/Sv.Columns.Entities.TlTestGlue.gen.csproj","bytes":3689,"sha":"8c27a1be94ffa5913b885ecd56b95216eb09fbbfa09f7037acebb11c81e41fae"},"props":{"path":"Sv.Columns.Entities.TlTestGlue/Sv.Columns.Entities.TlTestGlue.Analyzers.gen.props","bytes":1647,"sha":"d64d69da5d4d389ffc794f6504d266bfc5b880eef341fd49f19eede70e080d45"}},{"package":"com.sv.columns.entities","asmdef":"Sv.Columns.Entities.TlTests/Sv.Columns.Entities.TlTests.asmdef","assembly":"Sv.Columns.Entities.TlTests","asmdef_git":"2bb90b9656014153dbe19e6123664d7b71b6aaf5","project":{"path":"Sv.Columns.Entities.TlTests/Sv.Columns.Entities.TlTests.gen.csproj","bytes":4729,"sha":"9337c6070af04b967591b21ef715463e05012ba189f3ceb0eed777079c28cf6b"},"props":{"path":"Sv.Columns.Entities.TlTests/Sv.Columns.Entities.TlTests.Analyzers.gen.props","bytes":1644,"sha":"f9c125268e009e2b4e560c50c40c82bfacd9da5732907be30ac048920d9dd778"}},{"package":"com.sv.columns.entities","asmdef":"Sv.Columns.Entities/Sv.Columns.Entities.asmdef","assembly":"Sv.Columns.Entities","asmdef_git":"087133243eb6e23f3b5ffe7d01aded1ed62000ea","project":{"path":"Sv.Columns.Entities/Sv.Columns.Entities.gen.csproj","bytes":2724,"sha":"91a76238b2cf7ca35e5d06c84fc603de58588ab1e1b2ff79c29a8c90346924fc"},"props":{"path":"Sv.Columns.Entities/Sv.Columns.Entities.Analyzers.gen.props","bytes":1521,"sha":"d5c6dd1551f694dd87a48f5800c8a51dc5dd08c4bc67116fe310e3716e19418f"}},{"package":"com.tl.unity","asmdef":"Tl.Core/Tl.Core.asmdef","assembly":"Tl.Core","asmdef_git":"8315e7b58b64e2fa987190271130f0b050a3b869","project":{"path":"Tl.Core/Tl.Core.gen.csproj","bytes":1795,"sha":"868b89672424e5a9ba0313005efb96e44f5b913515bb4a3620838d55550177e4"},"props":null},{"package":"com.tl.unity","asmdef":"Tl.Unity.AutoKinds/Tl.Unity.AutoKinds.asmdef","assembly":"Tl.Unity.AutoKinds","asmdef_git":"aa51ee25c545dbf6ec1d4bdd9ba4433d78692c43","project":{"path":"Tl.Unity.AutoKinds/Tl.Unity.AutoKinds.gen.csproj","bytes":3236,"sha":"9b298b75dabe821f02b32ab489e8bbd030d26ac08f773a3ac3e5ea8bbadb09c0"},"props":{"path":"Tl.Unity.AutoKinds/Tl.Unity.AutoKinds.Analyzers.gen.props","bytes":1635,"sha":"e49e49d9f868d1741ce5e7868d6546ec54dd8df595e8839f05bb2aea7c2df255"}},{"package":"com.tl.unity","asmdef":"Tl.Unity.Bake.Tests/Tl.Unity.Bake.Tests.asmdef","assembly":"Tl.Unity.Bake.Tests","asmdef_git":"e29fe236be4e9bcfd85e998306abe341789efb52","project":{"path":"Tl.Unity.Bake.Tests/Tl.Unity.Bake.Tests.gen.csproj","bytes":3119,"sha":"bdb8d622372989ffdc24d831470c13af1a033567888bb48a51262cf8bbbceaf9"},"props":{"path":"Tl.Unity.Bake.Tests/Tl.Unity.Bake.Tests.Analyzers.gen.props","bytes":1636,"sha":"e03bcd26567e118d0a4e2c85034c21b4536f15ad52004cb4b4346d8af47d12dd"}},{"package":"com.tl.unity","asmdef":"Tl.Unity.Bake/Tl.Unity.Bake.asmdef","assembly":"Tl.Unity.Bake","asmdef_git":"14a9c6159cb3d821c78df820671f621c11f1af65","project":{"path":"Tl.Unity.Bake/Tl.Unity.Bake.gen.csproj","bytes":2200,"sha":"a0e90a523b88397fe17da0a0a6f58dd56e0521b9150b2b1d30da3df5f1cca90d"},"props":null},{"package":"com.tl.unity","asmdef":"Tl.Unity.CombineLaw.Tests/Tl.Unity.CombineLaw.Tests.asmdef","assembly":"Tl.Unity.CombineLaw.Tests","asmdef_git":"d1081224f3c573e1670ce6eeadc716d01fa3196e","project":{"path":"Tl.Unity.CombineLaw.Tests/Tl.Unity.CombineLaw.Tests.gen.csproj","bytes":3108,"sha":"79955860883d7e0ddd653a1d10c54e96fc1d894958bc49e39d9b4bb94ad93b32"},"props":{"path":"Tl.Unity.CombineLaw.Tests/Tl.Unity.CombineLaw.Tests.Analyzers.gen.props","bytes":1642,"sha":"e0a9b1cb79cbdb404f8ba99c0aea47d62100d400670a959cbdf432a68331eb9a"}},{"package":"com.tl.unity","asmdef":"Tl.Unity.Control/Tl.Unity.Control.asmdef","assembly":"Tl.Unity.Control","asmdef_git":"4c71f7a9c96d9829293e746a4c234039b8d7cc2c","project":{"path":"Tl.Unity.Control/Tl.Unity.Control.gen.csproj","bytes":3233,"sha":"0ca7da9f388fd2e59c64904a5b81b90183c7e61f21d2b4b33ac3533225af3b3f"},"props":{"path":"Tl.Unity.Control/Tl.Unity.Control.Analyzers.gen.props","bytes":1633,"sha":"632971c197b55486487f4afe7f0e7f53804de67989ac27c28ef0c2c31295c973"}},{"package":"com.tl.unity","asmdef":"Tl.Unity.Direct.Bench/Tl.Unity.Direct.Bench.asmdef","assembly":"Tl.Unity.Direct.Bench","asmdef_git":"6077893c16c65f0cc4bdfb18c4a588b89534520a","project":{"path":"Tl.Unity.Direct.Bench/Tl.Unity.Direct.Bench.gen.csproj","bytes":3113,"sha":"6d28dfdf34d5923243b86b8a7cb29ec29e478a8fa0d166b807cf6ac010f2489f"},"props":{"path":"Tl.Unity.Direct.Bench/Tl.Unity.Direct.Bench.Analyzers.gen.props","bytes":1638,"sha":"7e338929871d7597edefd7d5f42158035cc25670ef4af9c57c6a94e489b78d66"}},{"package":"com.tl.unity","asmdef":"Tl.Unity.Direct.Tests/Tl.Unity.Direct.Tests.asmdef","assembly":"Tl.Unity.Direct.Tests","asmdef_git":"d0a3e048fbd37a4b1113a04c174eeb0cc0353bd9","project":{"path":"Tl.Unity.Direct.Tests/Tl.Unity.Direct.Tests.gen.csproj","bytes":2897,"sha":"6293f873dbe2c236b77c2a1d9340a2d1fa3a9aa120557bfaf500e52d84eec915"},"props":{"path":"Tl.Unity.Direct.Tests/Tl.Unity.Direct.Tests.Analyzers.gen.props","bytes":1638,"sha":"ad88f13333258a7fc05526636e43b772c4049ace22d15f5f641ee0ef330691a6"}},{"package":"com.tl.unity","asmdef":"Tl.Unity.Direct/Tl.Unity.Direct.asmdef","assembly":"Tl.Unity.Direct","asmdef_git":"163aa141d0799e5f5e7fc80a6a102a6ad9bf3d4b","project":{"path":"Tl.Unity.Direct/Tl.Unity.Direct.gen.csproj","bytes":3208,"sha":"524badd3b2573fb21268a18517b063747ab9a52bbffe0d3822abffb975be8ea9"},"props":{"path":"Tl.Unity.Direct/Tl.Unity.Direct.Analyzers.gen.props","bytes":1632,"sha":"852d451773034ad22912fa5790e0cd7c50e870384addbd4561472ac1c54b2976"}},{"package":"com.tl.unity","asmdef":"Tl.Unity.Director.Editor.Tests/Tl.Unity.Director.Editor.Tests.asmdef","assembly":"Tl.Unity.Director.Editor.Tests","asmdef_git":"66f863c1e2360a9b7b242ad6d63efac798caaa84","project":{"path":"Tl.Unity.Director.Editor.Tests/Tl.Unity.Director.Editor.Tests.gen.csproj","bytes":2867,"sha":"50a4346c47cceb31559edaacf2f694d716d15cf6d3c13e34e25b901045c9dc77"},"props":{"path":"Tl.Unity.Director.Editor.Tests/Tl.Unity.Director.Editor.Tests.Analyzers.gen.props","bytes":1647,"sha":"3f4dd8f6cec25d0e5db9efea4aaf1d265361a522ded82b7da0398f907eeb7223"}},{"package":"com.tl.unity","asmdef":"Tl.Unity.Director.Tests/Tl.Unity.Director.Tests.asmdef","assembly":"Tl.Unity.Director.Tests","asmdef_git":"25e6ec70e17072c92ba0d7f85e9f77c8b3f3132f","project":{"path":"Tl.Unity.Director.Tests/Tl.Unity.Director.Tests.gen.csproj","bytes":2602,"sha":"c4559c783a9034e199f8651c3640f6877ee23d1c49c9f7ced9d39e9b7a31701b"},"props":{"path":"Tl.Unity.Director.Tests/Tl.Unity.Director.Tests.Analyzers.gen.props","bytes":1640,"sha":"992e8b4b6649d9599f89ab5fd1627b5522e7ca3c8a854b989934980e5615cca4"}},{"package":"com.tl.unity","asmdef":"Tl.Unity.Editor/Tl.Unity.Editor.asmdef","assembly":"Tl.Unity.Editor","asmdef_git":"f1045a611574b78b8f0afe60afedc8ae971574d9","project":{"path":"Tl.Unity.Editor/Tl.Unity.Editor.gen.csproj","bytes":3333,"sha":"3abe8de2fda088ab7e8a4d0ed22681806f80e99d39706ec0eb06843303b25faa"},"props":{"path":"Tl.Unity.Editor/Tl.Unity.Editor.Analyzers.gen.props","bytes":1632,"sha":"86a44b0414b19734f94eede819dcfed3ae1873d7bc223fb6f248c9bbf37a429a"}},{"package":"com.tl.unity","asmdef":"Tl.Unity.ForceContract/Tl.Unity.ForceContract.asmdef","assembly":"Tl.Unity.ForceContract","asmdef_git":"db9bae08af8cf3f28f78f3c5273f1f624a36fe43","project":{"path":"Tl.Unity.ForceContract/Tl.Unity.ForceContract.gen.csproj","bytes":3072,"sha":"719f625da81385d8ccd04391721c24e1350c9adfcad18033f1fd1912d6223ac8"},"props":{"path":"Tl.Unity.ForceContract/Tl.Unity.ForceContract.Analyzers.gen.props","bytes":1639,"sha":"0a38435796caa46771d429d0075157aa9becd1d5f3ff598d78ff85a5977337f0"}},{"package":"com.tl.unity","asmdef":"Tl.Unity.Generate.Plain/Tl.Unity.Generate.Plain.asmdef","assembly":"Tl.Unity.Generate.Plain","asmdef_git":"61605d408330050afe50f5425e933120d5512120","project":{"path":"Tl.Unity.Generate.Plain/Tl.Unity.Generate.Plain.gen.csproj","bytes":2578,"sha":"2b7db641c260ba00506d0a501ee52a8a2b6ea9ee9b7e3c9e0c4a0a4d9af95505"},"props":{"path":"Tl.Unity.Generate.Plain/Tl.Unity.Generate.Plain.Analyzers.gen.props","bytes":265,"sha":"85ce5d111c3346dcf6f92cda35814818d4dbd7d76b76a63739d7b59a77c6ccdf"}},{"package":"com.tl.unity","asmdef":"Tl.Unity.Generated.Tests/Tl.Unity.Generated.Tests.asmdef","assembly":"Tl.Unity.Generated.Tests","asmdef_git":"cf7aa2303b4edd94b8a6c903a5d7f90181dcd1f6","project":{"path":"Tl.Unity.Generated.Tests/Tl.Unity.Generated.Tests.gen.csproj","bytes":3804,"sha":"b63c904f3f2b9a4e332658a428f978b911f64856ee5b0b63ce7d70a6275eb2eb"},"props":{"path":"Tl.Unity.Generated.Tests/Tl.Unity.Generated.Tests.Analyzers.gen.props","bytes":1641,"sha":"038871af62e4c167e2c0a524a3603bc718b98aac08d235908f86a0dd738ad79b"}},{"package":"com.tl.unity","asmdef":"Tl.Unity.GoesBack.Tests/Tl.Unity.GoesBack.Tests.asmdef","assembly":"Tl.Unity.GoesBack.Tests","asmdef_git":"45064080180932ed90e02893467a1138ff436283","project":{"path":"Tl.Unity.GoesBack.Tests/Tl.Unity.GoesBack.Tests.gen.csproj","bytes":3090,"sha":"35805340b116ed0b3df22c7a3b94657567e70b1763c27818b1d671eff356f291"},"props":{"path":"Tl.Unity.GoesBack.Tests/Tl.Unity.GoesBack.Tests.Analyzers.gen.props","bytes":1640,"sha":"46ff0679c9eb4c0c2ea114ee1a019863fc14e5666a54bc10bcb850bfcb79ec7c"}},{"package":"com.tl.unity","asmdef":"Tl.Unity.GoesBackSample/Tl.Unity.GoesBackSample.asmdef","assembly":"Tl.Unity.GoesBackSample","asmdef_git":"ede571cb16f440a5bcd603026107cbfc213ebdf8","project":{"path":"Tl.Unity.GoesBackSample/Tl.Unity.GoesBackSample.gen.csproj","bytes":3185,"sha":"08c8d64a5c084d2e65747a7060199cdfb2d931de179d7a7528bc75fa8af9623d"},"props":{"path":"Tl.Unity.GoesBackSample/Tl.Unity.GoesBackSample.Analyzers.gen.props","bytes":1640,"sha":"474b6464ff37f30473506c40b4177d85ca73a2964a00aed7096657fa9e1025ab"}},{"package":"com.tl.unity","asmdef":"Tl.Unity.Kinds.Bench/Tl.Unity.Kinds.Bench.asmdef","assembly":"Tl.Unity.Kinds.Bench","asmdef_git":"352c0e3d97ff70618c32ef269ae87b8301260bf3","project":{"path":"Tl.Unity.Kinds.Bench/Tl.Unity.Kinds.Bench.gen.csproj","bytes":3286,"sha":"3bc53ebc94991b02409256e263b028c8725c615e84357613cbe5377e00f0fc96"},"props":{"path":"Tl.Unity.Kinds.Bench/Tl.Unity.Kinds.Bench.Analyzers.gen.props","bytes":1637,"sha":"a06f5e068b2296cdaf114bb7098561e32d712487c60a53a91a5259ea7fa941ee"}},{"package":"com.tl.unity","asmdef":"Tl.Unity.Kinds.Tests/Tl.Unity.Kinds.Tests.asmdef","assembly":"Tl.Unity.Kinds.Tests","asmdef_git":"84e998b99b24d3b99e6d8be71982687b3734221a","project":{"path":"Tl.Unity.Kinds.Tests/Tl.Unity.Kinds.Tests.gen.csproj","bytes":3045,"sha":"7a365101189f05e434e1a7d3f23d2484330c986fb6c3c481701316ea164b068b"},"props":{"path":"Tl.Unity.Kinds.Tests/Tl.Unity.Kinds.Tests.Analyzers.gen.props","bytes":1637,"sha":"68caece9515cd2e6aa6b267286bcbbda204e9f2c01560217caa42a47224cf9e7"}},{"package":"com.tl.unity","asmdef":"Tl.Unity.Kinds/Tl.Unity.Kinds.asmdef","assembly":"Tl.Unity.Kinds","asmdef_git":"2da092d9aff1996bc8ca8ef7418031ac9fedcc74","project":{"path":"Tl.Unity.Kinds/Tl.Unity.Kinds.gen.csproj","bytes":4382,"sha":"e43ced675204cfbe405c54f1ba8741f7b3aa352b2b17a4f1f9ce7a5f89148111"},"props":{"path":"Tl.Unity.Kinds/Tl.Unity.Kinds.Analyzers.gen.props","bytes":1631,"sha":"a9ba9c11ec7dbd6ea5b26e33d022378d478205c4f45d44d161aa9a6b2d75998b"}},{"package":"com.tl.unity","asmdef":"Tl.Unity.KindsPure.Bench/Tl.Unity.KindsPure.Bench.asmdef","assembly":"Tl.Unity.KindsPure.Bench","asmdef_git":"fdf5861ba261216f9a1d4d822277fd34cecc39eb","project":{"path":"Tl.Unity.KindsPure.Bench/Tl.Unity.KindsPure.Bench.gen.csproj","bytes":3314,"sha":"a4ac53f521764e35757f9fc1f5c10a76817fa5758ce1dec422375bde02b260db"},"props":{"path":"Tl.Unity.KindsPure.Bench/Tl.Unity.KindsPure.Bench.Analyzers.gen.props","bytes":1641,"sha":"7ab03cb3d1aa474e5798532be5e2e9eb2c5328c3e21009765d133c38a6aa76f6"}},{"package":"com.tl.unity","asmdef":"Tl.Unity.KindsPure.Tests/Tl.Unity.KindsPure.Tests.asmdef","assembly":"Tl.Unity.KindsPure.Tests","asmdef_git":"da45dd8dd4df0323c018e495d6b120fc58fffe82","project":{"path":"Tl.Unity.KindsPure.Tests/Tl.Unity.KindsPure.Tests.gen.csproj","bytes":3015,"sha":"f2a70767bd6de9e664b955c1ff2c94c9d7a073bb0c2accac97673874891c2d91"},"props":{"path":"Tl.Unity.KindsPure.Tests/Tl.Unity.KindsPure.Tests.Analyzers.gen.props","bytes":1641,"sha":"b5a13f5fa343fc47271f07a4b70995ac2d0fadd2cc2efe73312106ad6aa869e9"}},{"package":"com.tl.unity","asmdef":"Tl.Unity.KindsPure/Tl.Unity.KindsPure.asmdef","assembly":"Tl.Unity.KindsPure","asmdef_git":"bc3fc643b7da04cd948668bef25c0c5b1729316f","project":{"path":"Tl.Unity.KindsPure/Tl.Unity.KindsPure.gen.csproj","bytes":3221,"sha":"b87b0e3645808525a238e768dde84c2dbdda9f65a216f3ad5edd340d22203fbe"},"props":{"path":"Tl.Unity.KindsPure/Tl.Unity.KindsPure.Analyzers.gen.props","bytes":1635,"sha":"b9c1476e0ee1871c33eeb9b50b0d9ba87f6e4ca04fb388a837d7be3e4da69694"}},{"package":"com.tl.unity","asmdef":"Tl.Unity.Library.Tests/Tl.Unity.Library.Tests.asmdef","assembly":"Tl.Unity.Library.Tests","asmdef_git":"f12ef791c6b195cfd66f6fba381c4ecd7050b6da","project":{"path":"Tl.Unity.Library.Tests/Tl.Unity.Library.Tests.gen.csproj","bytes":3347,"sha":"59ffd9453863b2b501d3cf2d0dafc94be34526fe6fd2dcc48fa11baeeddf2460"},"props":{"path":"Tl.Unity.Library.Tests/Tl.Unity.Library.Tests.Analyzers.gen.props","bytes":1639,"sha":"63e719347411f26c69813699e7acb93aa477d0a690ec92ddf3123d2a62495117"}},{"package":"com.tl.unity","asmdef":"Tl.Unity.MenuEntries/Tl.Unity.MenuEntries.asmdef","assembly":"Tl.Unity.MenuEntries","asmdef_git":"7aab1a58ecb69c1d10bb2cf167bfeb3bc0aad6cc","project":{"path":"Tl.Unity.MenuEntries/Tl.Unity.MenuEntries.gen.csproj","bytes":3133,"sha":"64e857b1f1cd7de6251eeb3ff15eb4b616cf2a146af8ec695f0836ebbf253a23"},"props":{"path":"Tl.Unity.MenuEntries/Tl.Unity.MenuEntries.Analyzers.gen.props","bytes":1637,"sha":"bb322bbfd7d05f78c0523f7ddc44c4e423542a00d2db01550bc483058c858cb0"}},{"package":"com.tl.unity","asmdef":"Tl.Unity.PackedRows.Tests/Tl.Unity.PackedRows.Tests.asmdef","assembly":"Tl.Unity.PackedRows.Tests","asmdef_git":"70ece025b999fa347a8ceeff763fee4e8122e6c4","project":{"path":"Tl.Unity.PackedRows.Tests/Tl.Unity.PackedRows.Tests.gen.csproj","bytes":3108,"sha":"6b59d154b364d56c22672b45ff95a700672fbf495d61763d39e592d545642fb7"},"props":{"path":"Tl.Unity.PackedRows.Tests/Tl.Unity.PackedRows.Tests.Analyzers.gen.props","bytes":1642,"sha":"ee8089697c6411cabbc8f71b123cfcc60ed54e126edb94cea0f09bc4a32ec915"}},{"package":"com.tl.unity","asmdef":"Tl.Unity.Packs.Tests/Tl.Unity.Packs.Tests.asmdef","assembly":"Tl.Unity.Packs.Tests","asmdef_git":"63359c7d5fd3065beab6cf77eb5ddfd1c89152f3","project":{"path":"Tl.Unity.Packs.Tests/Tl.Unity.Packs.Tests.gen.csproj","bytes":4621,"sha":"754ca606f7ff3d770dde56976c5af6332d05a6faa8c2eb83470e2b055f591b2e"},"props":{"path":"Tl.Unity.Packs.Tests/Tl.Unity.Packs.Tests.Analyzers.gen.props","bytes":1637,"sha":"d4105c9d0011c4fae7e2cda2d7198467051825a851befb0f3c97caed2aaf0803"}},{"package":"com.tl.unity","asmdef":"Tl.Unity.Params.Tests/Tl.Unity.Params.Tests.asmdef","assembly":"Tl.Unity.Params.Tests","asmdef_git":"434281922168123043d3298c4aaf9a3a07aaea3e","project":{"path":"Tl.Unity.Params.Tests/Tl.Unity.Params.Tests.gen.csproj","bytes":3409,"sha":"1925d077c2da804893c66b3ac3ed6811a5d442f5022a2f765c16ff0fa7b125e9"},"props":{"path":"Tl.Unity.Params.Tests/Tl.Unity.Params.Tests.Analyzers.gen.props","bytes":1638,"sha":"335f79ef9f0cef7ec7c95940603bbb2c74265ebb39e9cf0e2d1c7169111840ba"}},{"package":"com.tl.unity","asmdef":"Tl.Unity.ParityGame/Tl.Unity.ParityGame.asmdef","assembly":"Tl.Unity.ParityGame","asmdef_git":"2e5281ebb882ad69961edb7f3d5a15e051767a4e","project":{"path":"Tl.Unity.ParityGame/Tl.Unity.ParityGame.gen.csproj","bytes":3317,"sha":"2cf69ba88a52e7725356b38d9c7984cded068202ba2468480038ca9b2755d2f1"},"props":{"path":"Tl.Unity.ParityGame/Tl.Unity.ParityGame.Analyzers.gen.props","bytes":1636,"sha":"b10775962158204e20b2da15ffb727c6f42b688a86205a29117d7beb061ccb48"}},{"package":"com.tl.unity","asmdef":"Tl.Unity.ParityPack/Tl.Unity.ParityPack.asmdef","assembly":"Tl.Unity.ParityPack","asmdef_git":"3127da8e3b973aff3eb88115c624d6cea0a77261","project":{"path":"Tl.Unity.ParityPack/Tl.Unity.ParityPack.gen.csproj","bytes":3228,"sha":"d3e894d23c4825df11030127b251bac9ab7e0047f80245b0a356f48d592d2f6a"},"props":{"path":"Tl.Unity.ParityPack/Tl.Unity.ParityPack.Analyzers.gen.props","bytes":1636,"sha":"1728f1181cd2f911d0a62d36a628059d4b085d361942a1320e2fb3bc64ea11e5"}},{"package":"com.tl.unity","asmdef":"Tl.Unity.ParityTests/Tl.Unity.ParityTests.asmdef","assembly":"Tl.Unity.ParityTests","asmdef_git":"7346647fb0ee0c25087aa6a4f6d29b80d3caec5d","project":{"path":"Tl.Unity.ParityTests/Tl.Unity.ParityTests.gen.csproj","bytes":3147,"sha":"9df96d8240a1f8d8f022cdefae7352e775785048ff3e1f55e9b13b4c0c15ccd4"},"props":{"path":"Tl.Unity.ParityTests/Tl.Unity.ParityTests.Analyzers.gen.props","bytes":1637,"sha":"21a3a908a335083f5db23c7e39521b5d9452da87cde0ff754117843341647a5a"}},{"package":"com.tl.unity","asmdef":"Tl.Unity.Plain.Tests/Tl.Unity.Plain.Tests.asmdef","assembly":"Tl.Unity.Plain.Tests","asmdef_git":"5e050fdef68c37b6a4086068c2a715d0f9a31e84","project":{"path":"Tl.Unity.Plain.Tests/Tl.Unity.Plain.Tests.gen.csproj","bytes":2587,"sha":"3df59f4bfb127feda5812b3ddf8062a9c7cd707e3c07ebe7a4b1734d7a9177e3"},"props":{"path":"Tl.Unity.Plain.Tests/Tl.Unity.Plain.Tests.Analyzers.gen.props","bytes":262,"sha":"f8dff59ab9ca78b6d95d051c87ef11b37967424b15b67a270210ffe681afe7cd"}},{"package":"com.tl.unity","asmdef":"Tl.Unity.Plain/Tl.Unity.Plain.asmdef","assembly":"Tl.Unity.Plain","asmdef_git":"8a9960b5d6bbdd51488a2038745b85ca1e8bef7e","project":{"path":"Tl.Unity.Plain/Tl.Unity.Plain.gen.csproj","bytes":2828,"sha":"53c75178e5953e2b6dba6c699217ae363395f06d7dac909ccd8179bb16143377"},"props":{"path":"Tl.Unity.Plain/Tl.Unity.Plain.Analyzers.gen.props","bytes":256,"sha":"2318dc32ee122001f72ee1297b0a8976b4f53bb6b129e7bb8e8ea05edc08be75"}},{"package":"com.tl.unity","asmdef":"Tl.Unity.PushGame/Tl.Unity.PushGame.asmdef","assembly":"Tl.Unity.PushGame","asmdef_git":"621896d586243cce358b351bc9ab602c3efc7a63","project":{"path":"Tl.Unity.PushGame/Tl.Unity.PushGame.gen.csproj","bytes":3301,"sha":"8fe84badc94b30d2d4ba93a7add38f0396800bbf9b71303d937b443e2d86e08f"},"props":{"path":"Tl.Unity.PushGame/Tl.Unity.PushGame.Analyzers.gen.props","bytes":1634,"sha":"a3d6dcf843b24db7dd66828e9b2bc839f8ce2fc4195ae320b437a4a16973f046"}},{"package":"com.tl.unity","asmdef":"Tl.Unity.PushPack/Tl.Unity.PushPack.asmdef","assembly":"Tl.Unity.PushPack","asmdef_git":"fae69bf2daad35e3e20de399a0d1fd5393a468d0","project":{"path":"Tl.Unity.PushPack/Tl.Unity.PushPack.gen.csproj","bytes":3216,"sha":"37c3a24ad560325d53acdf1057fec4212c18b22667d81677abc3baa8019ac75a"},"props":{"path":"Tl.Unity.PushPack/Tl.Unity.PushPack.Analyzers.gen.props","bytes":1634,"sha":"def250cfbf5569d2336a997ca76f32cc7ec6cb26e5c4830b9250fde319d9e2af"}},{"package":"com.tl.unity","asmdef":"Tl.Unity.PushTests/Tl.Unity.PushTests.asmdef","assembly":"Tl.Unity.PushTests","asmdef_git":"ec006ab7668859830cf68417dd791e84f249d3aa","project":{"path":"Tl.Unity.PushTests/Tl.Unity.PushTests.gen.csproj","bytes":3037,"sha":"517b6dfd9c79892b19cb296ef8aa09cec337762eb9f59801824d17afad7a0987"},"props":{"path":"Tl.Unity.PushTests/Tl.Unity.PushTests.Analyzers.gen.props","bytes":1635,"sha":"ee3e82515978c4bb744e34d980bb00ab47be50afd041b02bc2afe0aff002e7f3"}},{"package":"com.tl.unity","asmdef":"Tl.Unity.Record.Tests/Tl.Unity.Record.Tests.asmdef","assembly":"Tl.Unity.Record.Tests","asmdef_git":"6f7883a105d23d68b665382120c02166037e654d","project":{"path":"Tl.Unity.Record.Tests/Tl.Unity.Record.Tests.gen.csproj","bytes":3714,"sha":"2b8c773c9cd8d50b425211f083514a9964fa29e426e6ace510cd39ca048cf2b8"},"props":{"path":"Tl.Unity.Record.Tests/Tl.Unity.Record.Tests.Analyzers.gen.props","bytes":1638,"sha":"02bce1ff932efe172cfe943176047825388e15b4e95d845973dfab9fbbb97bee"}},{"package":"com.tl.unity","asmdef":"Tl.Unity.StartByCode/Tl.Unity.StartByCode.asmdef","assembly":"Tl.Unity.StartByCode","asmdef_git":"76c492fa8e2d9033d4db2e65a55b5342a6aa48c0","project":{"path":"Tl.Unity.StartByCode/Tl.Unity.StartByCode.gen.csproj","bytes":3174,"sha":"ff08a45880bc34210e2c928ac146a4b2bc21fc83886637c4d4d37a6279487952"},"props":{"path":"Tl.Unity.StartByCode/Tl.Unity.StartByCode.Analyzers.gen.props","bytes":1637,"sha":"e406e46300d39dcc0043b838a99e3b92a9e56c82e9bc53c54b6fab365d4f1683"}},{"package":"com.tl.unity","asmdef":"Tl.Unity.Testing/Tl.Unity.Testing.asmdef","assembly":"Tl.Unity.Testing","asmdef_git":"d6bb04e87a3eb486990d579fb966833ea4096b99","project":{"path":"Tl.Unity.Testing/Tl.Unity.Testing.gen.csproj","bytes":3195,"sha":"256e8dbd215c24c8f85b06e60e2348703b7cef81c4b57ab5100e1b8f07e0d2a8"},"props":{"path":"Tl.Unity.Testing/Tl.Unity.Testing.Analyzers.gen.props","bytes":1633,"sha":"b1904f36ba8abc5e3f0b1ac17e8c9b417ba0f9cc04fc62c9851f64195024ad2c"}},{"package":"com.tl.unity","asmdef":"Tl.Unity.Tests/Tl.Unity.Tests.asmdef","assembly":"Tl.Unity.Tests","asmdef_git":"14551901899f6691d454be59520d0d787b6df370","project":{"path":"Tl.Unity.Tests/Tl.Unity.Tests.gen.csproj","bytes":3218,"sha":"5f818b2ad3acfa8953b95311f20cc16abc01c0a332e7e9b90af0fbc786cb0321"},"props":{"path":"Tl.Unity.Tests/Tl.Unity.Tests.Analyzers.gen.props","bytes":1631,"sha":"a4f45f9118ce63cdec3c86c5a66d1c46bb8300b3e834564ccb7af11bb9e442b3"}},{"package":"com.tl.unity","asmdef":"Tl.Unity.Tracks.Editor.Studio/Tl.Unity.Tracks.Editor.Studio.asmdef","assembly":"Tl.Unity.Tracks.Editor.Studio","asmdef_git":"657fc24b462351abc76839dada4e0ddaa0866939","project":{"path":"Tl.Unity.Tracks.Editor.Studio/Tl.Unity.Tracks.Editor.Studio.gen.csproj","bytes":3034,"sha":"a9bed4b59dff256821ed977541bf3c686f37b92fe9b255ef5676901697db68d9"},"props":{"path":"Tl.Unity.Tracks.Editor.Studio/Tl.Unity.Tracks.Editor.Studio.Analyzers.gen.props","bytes":1646,"sha":"362ebaa8d8ae8b3d48c3975115f3437da15d46bab3bbb62e0842b4c317ee5e94"}},{"package":"com.tl.unity","asmdef":"Tl.Unity.Tracks.Editor/Tl.Unity.Tracks.Editor.asmdef","assembly":"Tl.Unity.Tracks.Editor","asmdef_git":"9194d110002514a78d986b2f3b383aafe42184c7","project":{"path":"Tl.Unity.Tracks.Editor/Tl.Unity.Tracks.Editor.gen.csproj","bytes":3892,"sha":"592732c9c75cc9cb12d14f509fcd067fcd08a826596c445ed19f6f456a1ce26f"},"props":{"path":"Tl.Unity.Tracks.Editor/Tl.Unity.Tracks.Editor.Analyzers.gen.props","bytes":1639,"sha":"c71a48acb93220d72d61afe5afe3bb0b52dc71a05e6d9968bfc40ab057b4f37b"}},{"package":"com.tl.unity","asmdef":"Tl.Unity.Tracks.Tests/Tl.Unity.Tracks.Tests.asmdef","assembly":"Tl.Unity.Tracks.Tests","asmdef_git":"ac492184c9a36d10efd0f9a2da5bb23de647f499","project":{"path":"Tl.Unity.Tracks.Tests/Tl.Unity.Tracks.Tests.gen.csproj","bytes":4074,"sha":"61cdae26773324a1f924e2486f1f9317c04e34dfdf04f6b7f444be8123c37129"},"props":{"path":"Tl.Unity.Tracks.Tests/Tl.Unity.Tracks.Tests.Analyzers.gen.props","bytes":1638,"sha":"710ea9f183bcb8f4fd954d96942f398a2f8c1f9d63b0fab55ac2cf8199db77f6"}},{"package":"com.tl.unity","asmdef":"Tl.Unity.Tracks/Tl.Unity.Tracks.asmdef","assembly":"Tl.Unity.Tracks","asmdef_git":"22bc93c5839ccf12faef2a203c2722a33077a484","project":{"path":"Tl.Unity.Tracks/Tl.Unity.Tracks.gen.csproj","bytes":2842,"sha":"b454147893730f8b64cc82c561958036ee38ca98308ca164a9d6ce1be1c773a6"},"props":{"path":"Tl.Unity.Tracks/Tl.Unity.Tracks.Analyzers.gen.props","bytes":1632,"sha":"a0df47871b3caad2be572ec190b5a5975654a1b696db277b617eac72c393a06a"}},{"package":"com.tl.unity","asmdef":"Tl.Unity.Visibility.Tests/Tl.Unity.Visibility.Tests.asmdef","assembly":"Tl.Unity.Visibility.Tests","asmdef_git":"02cf4b4301df7c4c3324b512707fa203728e75a8","project":{"path":"Tl.Unity.Visibility.Tests/Tl.Unity.Visibility.Tests.gen.csproj","bytes":3203,"sha":"422f05ab7a6ef1054923a1a04d6eb272056a16d6876dcc23d2c81084222ed108"},"props":{"path":"Tl.Unity.Visibility.Tests/Tl.Unity.Visibility.Tests.Analyzers.gen.props","bytes":1642,"sha":"d946b7dea4225a1de9dbb5b8d8abb04a9cfd38161b05f04b7585e8b0dbfb85fd"}},{"package":"com.tl.unity","asmdef":"Tl.Unity.Visibility/Tl.Unity.Visibility.asmdef","assembly":"Tl.Unity.Visibility","asmdef_git":"378e94b438bdcef7d0b3027f7a263dcf7253a89b","project":{"path":"Tl.Unity.Visibility/Tl.Unity.Visibility.gen.csproj","bytes":3209,"sha":"2f8b2953bdfedcd5f29ab596d038bcdf57064480a256e39be710fd8e638eba48"},"props":{"path":"Tl.Unity.Visibility/Tl.Unity.Visibility.Analyzers.gen.props","bytes":1636,"sha":"96d4cfcb2a1c43d9fb8ade4f542661507c5ca79ea6f476ecd7172c6fefcdfab0"}},{"package":"com.tl.unity","asmdef":"Tl.Unity/Tl.Unity.asmdef","assembly":"Tl.Unity","asmdef_git":"3e46cfe95224a75aeed6ee0e39357d79ac5220a1","project":{"path":"Tl.Unity/Tl.Unity.gen.csproj","bytes":2920,"sha":"ae81643f902ee61f73afdbb72565339dca6934e79a8a2d28ec2cf7a518949aec"},"props":{"path":"Tl.Unity/Tl.Unity.Analyzers.gen.props","bytes":1625,"sha":"e2c4372f64c3e00f406b8f50e4bd451f727755649673dd223e34027ab21d859f"}},{"package":"com.tl.unity","asmdef":"Unity.Tl.CodeGen/Unity.Tl.CodeGen.asmdef","assembly":"Unity.Tl.CodeGen","asmdef_git":"0ea6bf2198f0b0b465297b181ea28ef7d9979dd0","project":{"path":"Unity.Tl.CodeGen/Unity.Tl.CodeGen.gen.csproj","bytes":2108,"sha":"45b5f70b3e0740d6d0269251a5406b6ee5c1e982915d4863e9c04eceb8c548a2"},"props":null}]''')
XML_ATTR = re.compile(rb'([A-Za-z_:][A-Za-z0-9_:.-]*)\s*=\s*([\x22\x27])(.*?)\2', re.DOTALL)
REFS = frozenset(("ProjectReference", "Reference", "PackageReference", "Analyzer", "Import", "Compile",
                  "FrameworkReference", "Using", "AdditionalFiles", "EditorConfigFiles"))
FLAGS = frozenset(("AssemblyName", "RootNamespace", "TargetFramework", "TargetFrameworks", "LangVersion",
                   "DefineConstants", "Optimize", "AllowUnsafeBlocks", "CheckForOverflowUnderflow", "Nullable",
                   "PlatformTarget", "TreatWarningsAsErrors", "WarningsAsErrors", "NoWarn",
                   "EnableDefaultCompileItems", "DebugType", "DebugSymbols", "Deterministic", "WarningLevel"))
BOUNDARY = frozenset((b"/", b" ", b"\t", b"\r", b"\n", b";", b'"', b"'"))

class Hold(RuntimeError):
    pass

def require(ok, message):
    if not ok:
        raise Hold(message)

def sha(data):
    return hashlib.sha256(data).hexdigest()

def canonical(value):
    return (json.dumps(value, sort_keys=True, indent=2) + "\n").encode()


LOCAL_SENSITIVE_PARTS = frozenset((".git", ".ssh", ".gnupg", ".aws", ".azure", ".kube", ".secrets", "secrets",
                                   "credentials", "credentials.json", "secrets.json", "passwords", "passwords.txt",
                                   "id_rsa", "id_ed25519", "id_ecdsa", ".netrc", ".npmrc", ".pypirc",
                                   ".git-credentials", "weights", "models", "model-weights", "audio",
                                   "recordings", "private-keys"))
LOCAL_SENSITIVE_EXTENSIONS = frozenset(("pem", "key", "pfx", "p12", "kdbx", "jks", "ovpn", "creds", "token",
                                        "safetensors", "onnx", "gguf", "pt", "pth", "ckpt", "tflite",
                                        "wav", "mp3", "flac", "ogg", "m4a", "aac", "opus", "mid",
                                        "midi", "aiff", "mp4", "mov"))

def safe_local_rel(relative):
    if not isinstance(relative, str) or len(relative) > 512 or not relative or "\\" in relative or any(ord(c) < 32 for c in relative):
        return False
    rel = PurePosixPath(relative)
    if rel.is_absolute() or ".." in rel.parts or str(rel) != relative:
        return False
    for part in rel.parts:
        lower = part.casefold()
        if (lower in LOCAL_SENSITIVE_PARTS or lower == ".env" or lower.startswith(".env.") or
            re.search(r"(?:^|[._-])(?:password|secret|credentials?|private[_-]key|access[_-]token|api[_-]key)(?:[._-]|$)", lower) or
            lower.rsplit(".", 1)[-1] in LOCAL_SENSITIVE_EXTENSIONS):
            return False
    return True


def git_blob(data):
    return hashlib.sha1(("blob %d\0" % len(data)).encode() + data).hexdigest()

def safe_name(path):
    return safe_local_rel(path) and all(32 <= ord(c) < 127 for c in path)

def file_identity(st):
    return (st.st_dev, st.st_ino, st.st_mode, st.st_uid, st.st_nlink, st.st_size,
            st.st_mtime_ns, st.st_ctime_ns)

def directory_identity(st):
    return (st.st_dev, st.st_ino, st.st_mode, st.st_uid)

class OwnedRoot:
    def __init__(self, root):
        self.root = root
        self.fd = None
        self.directory_checks = {}
        self.files = {}
        home = root.parent.parent
        parent = root.parent
        for path in (home, parent, root):
            st = path.lstat()
            require(stat.S_ISDIR(st.st_mode) and st.st_uid == os.geteuid() and path.resolve(strict=True) == path,
                    "Old run path is absent, linked or foreign.")
        require(root.lstat().st_mode & 0o077 == 0, "Old run root is not private.")
        fd = os.open(root, os.O_RDONLY | os.O_DIRECTORY | os.O_NOFOLLOW)
        try:
            self.identity = directory_identity(os.fstat(fd))
            require(self.identity == directory_identity(root.lstat()), "Old root identity changed.")
            self.fd = fd
        except Exception:
            os.close(fd)
            raise

    def close(self):
        if self.fd is not None:
            os.close(self.fd)
            self.fd = None

    def verify_root(self):
        require(self.fd is not None and self.root.resolve(strict=True) == self.root and
                directory_identity(self.root.lstat()) == self.identity == directory_identity(os.fstat(self.fd)),
                "Old root identity changed.")

    def read(self, relative, maximum, expected_sha=None, expected_size=None):
        require(safe_name(relative), "Input path is not within the fixed safe inventory.")
        pieces = PurePosixPath(relative).parts
        require(bool(pieces), "Empty input path.")
        self.verify_root()
        fd = os.dup(self.fd)
        try:
            components = []
            for part in pieces[:-1]:
                components.append(part)
                st = os.stat(part, dir_fd=fd, follow_symlinks=False)
                require(stat.S_ISDIR(st.st_mode) and st.st_uid == os.geteuid() and st.st_dev == self.identity[0],
                        "Nonregular, foreign or different-device input directory.")
                child = os.open(part, os.O_RDONLY | os.O_DIRECTORY | os.O_NOFOLLOW, dir_fd=fd)
                try:
                    identity = directory_identity(os.fstat(child))
                    key = "/".join(components)
                    require(identity == directory_identity(st) == directory_identity(os.stat(part, dir_fd=fd, follow_symlinks=False)),
                            "Input directory changed before reading.")
                    if key in self.directory_checks:
                        require(self.directory_checks[key] == identity, "Input directory identity drift.")
                    else:
                        self.directory_checks[key] = identity
                except Exception:
                    os.close(child)
                    raise
                os.close(fd)
                fd = child
            name = pieces[-1]
            st = os.stat(name, dir_fd=fd, follow_symlinks=False)
            require(stat.S_ISREG(st.st_mode) and st.st_uid == os.geteuid() and st.st_dev == self.identity[0] and st.st_nlink == 1 and
                    0 <= st.st_size <= maximum and (expected_size is None or st.st_size == expected_size),
                    "Nonregular, linked, foreign, or oversized exact input.")
            expected_identity = file_identity(st)
            raw_fd = os.open(name, os.O_RDONLY | os.O_NOFOLLOW | os.O_NONBLOCK, dir_fd=fd)
            with os.fdopen(raw_fd, "rb") as handle:
                require(file_identity(os.fstat(handle.fileno())) == expected_identity, "Input identity changed before read.")
                data = handle.read(maximum + 1)
                require(len(data) == st.st_size and file_identity(os.fstat(handle.fileno())) == expected_identity,
                        "Input changed during read.")
            require(file_identity(os.stat(name, dir_fd=fd, follow_symlinks=False)) == expected_identity,
                    "Input changed after read.")
            digest = sha(data)
            require(expected_sha is None or digest == expected_sha, "Exact observed input hash changed.")
            identity_record = (expected_identity, digest, len(data))
            if relative in self.files:
                require(self.files[relative] == identity_record, "Known input identity or bytes drifted.")
            else:
                self.files[relative] = identity_record
            return data
        finally:
            os.close(fd)

def git(repo, *args):
    require(repo.resolve(strict=True) == repo and repo.lstat().st_uid == os.geteuid(), "Source root identity unavailable.")
    control = repo / ".git"
    st = control.lstat()
    require(stat.S_ISDIR(st.st_mode) and st.st_uid == os.geteuid() and control.resolve(strict=True) == control,
            "Exact source control metadata is not canonical.")
    return subprocess.check_output(["git", "--no-optional-locks", "-C", str(repo), *args],
                                   stderr=subprocess.DEVNULL, timeout=20).decode("utf-8")

def source_index(baseline):
    for relative, head, tree in (("stock", BASE, BASE_TREE), ("tl", TL, TL_TREE)):
        repo = OLD_ROOT / relative
        require(git(repo, "rev-parse", "HEAD", "HEAD^{tree}").splitlines() == [head, tree], "Exact old source HEAD/tree differs.")
    result = {}
    for package, (which, relative, denominator) in PACKAGES.items():
        root = OLD_ROOT / which
        values = [x for x in git(root, "ls-files", "-z", "--cached", "--", relative).split("\0") if x]
        require(len(values) == denominator and len(set(values)) == denominator, "Tracked index denominator changed.")
        require(all(x.startswith(relative + "/") and safe_name(x[len(relative)+1:]) for x in values),
                "Tracked index contains an invalid path.")
        names = sorted(x[len(relative)+1:] for x in values)
        old = baseline[package]
        require(old["expected_tracked_files"] == denominator and old["tracked_paths"] == names and
                sorted(old["files"]) == names and old["untracked_paths"] == [] and old["blocked"] == [] and
                old["sensitive_or_invalid_paths_rejected"] == 0,
                "Exact previous tracked baseline differs from current index.")
        result[package] = {"tracked_count":denominator,"tracked_paths_sha256":sha(canonical(names))}
    return result

def check_host(root):
    require(os.environ.get("RUNNER_NAME") == "sv-unity-local-linux" and os.environ.get("RUNNER_OS") == "Linux" and
            os.environ.get("RUNNER_ARCH") == "X64" and Path.home() == Path("/home/i") and
            os.environ.get("ACTIONS_RUNNER_HOOK_JOB_STARTED") == "/home/i/actions-runners/hooks/job-started.sh" and
            os.environ.get("ACTIONS_RUNNER_HOOK_JOB_COMPLETED") == "/home/i/actions-runners/hooks/job-completed.sh",
            "Original approved same-host hook route unavailable.")
    data = root.read("receipts/01-stock-create.json", 4*1024*1024, OLD_RECEIPT)
    receipt = json.loads(data)
    host = receipt["host"]
    boot = sha(Path("/proc/sys/kernel/random/boot_id").read_bytes())
    require(receipt["phase"] == "01-stock-create" and receipt["variant"] == "stock" and receipt["kind"] == "create" and
            receipt["index"] == 0 and receipt["previous"] == "GENESIS" and
            receipt["status"] == "PHASE_VERIFIED_PENDING_NEXT_HOOK" and
            receipt["local_baseline_sha256"]["stock"] == OLD_BASELINE and
            host["runner"] == "sv-unity-local-linux" and host["os"] == "Linux" and host["arch"] == "X64" and
            host["controller"] == OLD_HEAD and host["controller_tree"] == OLD_TREE and host["wall_anchor"] == OLD_ANCHOR and
            host["root"] == str(OLD_ROOT) and host["uid"] == os.geteuid() and
            host["root_dev"] == root.identity[0] and host["root_inode"] == root.identity[1] and
            host["boot_sha256"] == boot and host["kernel"] == os.uname().release and
            host["processor_count"] == len(os.sched_getaffinity(0)) == 32,
            "Original host or phase-01 receipt identity changed.")
    baseline = json.loads(root.read("local-baselines/stock.json", 4*1024*1024, OLD_BASELINE))
    require(set(baseline) == set(PACKAGES), "Old baseline package set differs.")
    return baseline, {"original_receipt_sha256":OLD_RECEIPT,"baseline_sha256":OLD_BASELINE,
                      "boot_sha256":boot,"root_dev":root.identity[0],"root_inode":root.identity[1],
                      "runner":host["runner"],"controller":OLD_HEAD,"controller_tree":OLD_TREE}

def safe_xml_name(value):
    local = value.split("|")[-1]
    return local if re.fullmatch(r"[A-Za-z_][A-Za-z0-9_.-]{0,79}", local) and not re.search(
        r"(?i)(secret|password|credential|token|private[_.-]?key)", local) else "OTHER_XML_NAME"

def analyze(data, expected_name, old_root):
    parser = expat.ParserCreate(namespace_separator="|")
    stack, spans, cdata = [], [], []
    elements, attrs, facts = Counter(), Counter(), {}
    names, roots = [], []

    def span(start, end, rank, kind, tag="", attribute="", parent=""):
        require(0 <= start <= end <= len(data), "Invalid XML structural span.")
        spans.append((start, end, rank, kind, safe_xml_name(tag) if tag else "",
                      safe_xml_name(attribute) if attribute else "", safe_xml_name(parent) if parent else ""))

    def reject(*_):
        raise Hold("DTD or entity declarations are not allowed.")

    def start(name, attributes):
        local = name.split("|")[-1]
        parent = stack[-1]["name"] if stack else ""
        if not stack:
            roots.append(name)
        elements[safe_xml_name(name)] += 1
        for key in attributes:
            attrs[safe_xml_name(name) + "@" + safe_xml_name(key)] += 1
        stack.append({"name": name, "local": local, "text": [], "attrs": attributes})
        p = parser.CurrentByteIndex
        end, quote = p, None
        while end < len(data):
            c = data[end]
            if quote is not None:
                if c == quote:
                    quote = None
            elif c in (34, 39):
                quote = c
            elif c == 62:
                break
            end += 1
        require(end < len(data), "Invalid XML start-tag range.")
        span(p, end + 1, 3, "open-tag-nonvalue", name, parent=parent)
        for match in XML_ATTR.finditer(data[p:end+1]):
            attr = match[1].decode("ascii").split(":")[-1]
            span(p+match.start(3), p+match.end(3), 0, "attribute-value", name, attr, parent)

    def end(_name):
        item = stack.pop()
        if item["local"] in FLAGS | REFS:
            value = "".join(item["text"])
            # Attribute values and text are hashed only; no raw XML values leave the process.
            fact = {"text_sha256": sha(value.encode()), "attributes_sha256": sha(canonical(item["attrs"]))}
            facts.setdefault(item["local"], []).append(fact)
            if item["local"] == "AssemblyName":
                names.append(value.strip() == expected_name)

    def text(value):
        if not stack:
            return
        stack[-1]["text"].append(value)
        p = parser.CurrentByteIndex
        raw = value.encode("utf-8")
        name = stack[-1]["name"]
        parent = stack[-2]["name"] if len(stack) > 1 else ""
        if data[p:p+len(raw)] == raw:
            span(p, p+len(raw), 0, "cdata-text" if cdata else "element-text", name, parent=parent)
        elif not cdata and p < len(data) and data[p:p+1] not in (b"<", b"&"):
            ends = [i for i in (data.find(b"<", p), data.find(b"&", p)) if i >= 0]
            span(p, min(ends) if ends else len(data), 1, "element-text-raw", name, parent=parent)

    def comment(_value):
        p = parser.CurrentByteIndex
        e = data.find(b"-->", p+4)
        require(data[p:p+4] == b"<!--" and e >= 0, "Invalid XML comment span.")
        span(p+4, e, 0, "comment-noncontent", stack[-1]["name"] if stack else "")

    def pi(target, _value):
        p = parser.CurrentByteIndex
        e = data.find(b"?>", p+2)
        require(data[p:p+2] == b"<?" and e >= 0, "Invalid XML PI span.")
        span(p+2, e, 0, "processing-instruction", target)

    def cdata_start():
        p = parser.CurrentByteIndex
        require(data[p:p+9] == b"<![CDATA[", "Invalid CDATA start.")
        cdata.append(p+9)

    def cdata_end():
        p = parser.CurrentByteIndex
        require(data[p:p+3] == b"]]>", "Invalid CDATA end.")
        span(cdata.pop(), p, 2, "cdata-raw", stack[-1]["name"] if stack else "")

    parser.StartDoctypeDeclHandler = reject
    parser.ExternalEntityRefHandler = reject
    parser.EntityDeclHandler = reject
    parser.StartElementHandler = start
    parser.EndElementHandler = end
    parser.CharacterDataHandler = text
    parser.CommentHandler = comment
    parser.ProcessingInstructionHandler = pi
    parser.StartCdataSectionHandler = cdata_start
    parser.EndCdataSectionHandler = cdata_end
    parser.Parse(data, True)
    require(not stack and not cdata and roots in (["Project"], ["http://schemas.microsoft.com/developer/msbuild/2003|Project"]),
            "Unexpected generated XML root or structure.")
    prefixes = [(old_root + b"/probes/stock", "stock-project"), (old_root + b"/stock", "stock-package"),
                (old_root + b"/tl", "tl-source"), (old_root, "owned-root-unclassified")]
    contexts = Counter()
    position = 0
    occurrences = 0
    while True:
        found = data.find(old_root, position)
        if found < 0:
            break
        position = found + len(old_root)
        occurrences += 1
        require(occurrences <= 1000, "Owned root occurrence limit exceeded.")
        prefix, category = next((prefix, label) for prefix, label in prefixes if data.startswith(prefix, found)
                                and (label == "owned-root-unclassified" or found+len(prefix) == len(data)
                                     or data[found+len(prefix):found+len(prefix)+1] in BOUNDARY))
        after = found + len(prefix)
        matches = sorted((s for s in spans if s[0] <= found and after <= s[1]), key=lambda s: (s[2], s[1]-s[0]))
        if not matches or len(matches) > 1 and (matches[0][2], matches[0][1]-matches[0][0]) == (matches[1][2], matches[1][1]-matches[1][0]):
            kind, tag, attr, parent, left, right = "outside-or-ambiguous", "", "", "", False, False
        else:
            a, b, _, kind, tag, attr, parent = matches[0]
            left = found == a or data[found-1:found] in BOUNDARY or data[a:found] == b"file://"
            right = after == b or data[after:after+1] in BOUNDARY
        contexts[(category, kind, tag, attr, parent, bool(left), bool(right))] += 1
    require(occurrences == data.count(old_root), "Unexpected owned-root occurrence accounting.")
    return {"xml_root": "Project", "msbuild_namespace": "|" in roots[0], "element_counts": dict(elements),
            "attribute_counts": dict(attrs), "reference_and_flag_facts": facts,
            "assembly_name_elements": len(names), "all_explicit_assembly_names_match": all(names) if names else None,
            "owned_root_occurrences": occurrences,
            "contexts": [{"prefix_class": k[0], "kind": k[1], "tag": k[2], "attribute": k[3], "parent": k[4],
                          "left_boundary": k[5], "right_boundary": k[6], "count": v} for k,v in sorted(contexts.items())]}


def collect(root):
    baseline, host = check_host(root)
    first_index = source_index(baseline)
    path_rows = []
    exact = set()
    asmdefs = set()
    project_count = props_count = 0
    shapes = []
    holds = 0
    total_bytes = 0
    for mapping in MAPPING:
        package = mapping["package"]
        which, base, _ = PACKAGES[package]
        assembly = mapping["assembly"]
        relative = mapping["asmdef"]
        require(safe_name(relative) and relative.endswith("/"+assembly+".asmdef"), "Unexpected exact asmdef mapping.")
        require((package,relative) not in asmdefs, "Duplicate asmdef identity.")
        asmdefs.add((package,relative))
        item = baseline[package]["files"][relative]
        require(item["classification"] == "tracked", "Asmdef is not in exact old tracked baseline.")
        prefix = which + "/" + base + "/"
        path = prefix + relative
        raw = root.read(path, 64*1024, item["sha256"], item["bytes"])
        require(git_blob(raw) == mapping["asmdef_git"] and json.loads(raw.decode("utf-8-sig"))["name"] == assembly,
                "Exact pinned asmdef source or name changed.")
        path_rows.append({"kind":"asmdef","package":package,"relative":relative,
                          "git_blob":mapping["asmdef_git"],"sha256":sha(raw),"bytes":len(raw),"assembly":assembly})
        stem=relative.removesuffix(".asmdef")
        for kind, generated, suffix in (("project",mapping["project"],".gen.csproj"),
                                        ("analyzers",mapping["props"],".Analyzers.gen.props")):
            if generated is None:
                require(kind=="analyzers", "Missing exact observed project.")
                continue
            rel=generated["path"]
            require(safe_name(rel) and rel==stem+suffix and rel not in baseline[package]["files"] and
                    (package,rel) not in exact, "Unexpected or duplicate sealed generated path.")
            exact.add((package,rel))
            if kind=="project":
                project_count+=1
            else:
                props_count+=1
            source=prefix+rel
            require(type(generated["bytes"]) is int and 0<generated["bytes"]<=64*1024,
                    "Unexpected sealed generated size.")
            content=root.read(source,64*1024,generated["sha"],generated["bytes"])
            total_bytes+=len(content)
            row={"kind":kind,"package":package,"relative":rel,"assembly":assembly,
                 "asmdef_git":mapping["asmdef_git"],"bytes":len(content),"sha256":sha(content)}
            try:
                fact=analyze(content,assembly,str(OLD_ROOT).encode("utf-8"))
                explicit=fact["assembly_name_elements"]
                ok=(explicit==1 and fact["all_explicit_assembly_names_match"] is True) if kind=="project" else (
                    explicit==0 or fact["all_explicit_assembly_names_match"] is True)
                row.update({"structure":fact,"assembly_identity_match":ok})
                if not ok:
                    holds+=1
            except (Hold,expat.ExpatError,UnicodeError,ValueError):
                row["structure_status"]="HOLD_XML_OR_IDENTITY"
                holds+=1
            shapes.append(row)
    require(len(asmdefs)==62 and len(exact)==118 and project_count==62 and props_count==56 and len(shapes)==118 and
            total_bytes==282634, "Sealed generated file denominator or bytes differs.")
    final_baseline, final_host = check_host(root)
    require(final_host==host and final_baseline==baseline and source_index(final_baseline)==first_index,
            "Initial/final old root or index custody differed.")
    observed=dict(root.files)
    require(len(observed)==182, "Known input receipt denominator differs.")
    directory_count=len(root.directory_checks)
    for relative, (identity,digest,size) in sorted(observed.items()):
        root.read(relative,max(size,1),digest,size)
    final_baseline, final_host = check_host(root)
    require(final_host==host and final_baseline==baseline and source_index(final_baseline)==first_index,
            "Final index or host custody after known-file re-read differed.")
    root.verify_root()
    require(root.files==observed and len(root.directory_checks)==directory_count, "Read-only custody receipt drift.")
    return {"status":"STRUCTURE_RECORDED_REVIEW_REQUIRED" if holds==0 else "HOLD_STRUCTURE",
            "old_run":52875578766,"old_head":OLD_HEAD,"artifact_id":18292259951,"old_archive_sha256":OLD_ARCHIVE,
            "post_manifest_sha256":OLD_POST_MANIFEST,"post_diff_sha256":OLD_POST_DIFF,
            "custody":host,"source_index_initial_final":first_index,"asmdefs":path_rows,
            "generated":shapes,"project_count":project_count,"analyzer_count":props_count,
            "exact_generated_bytes":total_bytes,"structural_holds":holds,
            "known_input_count":len(observed),"known_directory_count":directory_count,
            "normalization":"none; requires independent exact-context review",
            "scope":"old hash-sealed 118 generated files and 62 mapped asmdefs; index identity, no unrelated file scan; no Editor/workload"}

def main():
    e=os.environ
    require(e["GITHUB_REPOSITORY"]=="IAFahim/sv" and e["GITHUB_ACTOR"]==e["GITHUB_TRIGGERING_ACTOR"]=="IAFahim" and
            e["GITHUB_EVENT_NAME"]=="push" and e["GITHUB_REF"]==PROOF_BRANCH and e["GITHUB_RUN_ATTEMPT"]=="1" and
            e["GITHUB_WORKFLOW_REF"]=="IAFahim/sv/"+WORKFLOW+"@"+PROOF_BRANCH and
            re.fullmatch(r"[1-9][0-9]{0,19}",e["GITHUB_RUN_ID"]) and re.fullmatch(r"[a-f0-9]{40}",e["GITHUB_SHA"]),
            "Not the exact owner validation push.")
    workspace=Path(e["GITHUB_WORKSPACE"])
    require(workspace.is_dir() and workspace.resolve(strict=True)==workspace and workspace.lstat().st_uid==os.geteuid(),
            "Validation workspace is not canonical and owned.")
    controller_name="sv223-structure-controller-"+e["GITHUB_RUN_ID"]+"-1"
    require(e.get("SV223_STRUCTURE_CONTROLLER")==controller_name, "Validation controller name is not the exact unique run path.")
    controller=workspace/controller_name
    require(git(controller,"rev-parse","HEAD").strip()==e["GITHUB_SHA"] and
            git(controller,"show","-s","--format=%P","HEAD").strip()==BASE and
            git(controller,"rev-parse","HEAD^{tree}").strip()==e["SV223_STRUCTURE_TREE"] and
            sorted(git(controller,"diff","--name-status","HEAD^","HEAD").splitlines())==sorted(("A\t"+WORKFLOW,"A\t"+SCRIPT)),
            "Validation controller ancestry or scope differs.")
    event_path=Path(e["GITHUB_EVENT_PATH"])
    event=json.loads(event_path.read_bytes())
    require(event["repository"]["id"]==1393621634 and event["sender"]["login"]=="IAFahim" and
            event["after"]==e["GITHUB_SHA"] and event["before"]=="0"*40 and
            event["created"] is True and event["forced"] is False and event["deleted"] is False,
            "Not the exact first owner branch creation.")
    require(len(MAPPING)==62 and {row["package"] for row in MAPPING}==set(PACKAGES), "Wrong sealed mapping.")
    temp=Path(e["RUNNER_TEMP"])
    require(temp.resolve(strict=True)==temp and temp.lstat().st_uid==os.geteuid(), "Output root is not canonical and owned.")
    output=temp/("sv223-generated-structure-"+e["GITHUB_RUN_ID"]+"-1.json")
    require(not output.exists() and not output.is_symlink(), "Output receipt already exists.")
    root=OwnedRoot(OLD_ROOT)
    try:
        report=collect(root)
    finally:
        root.close()
    data=canonical(report)
    require(len(data)<=4*1024*1024, "Structural receipt exceeds bound.")
    fd=os.open(output,os.O_WRONLY|os.O_CREAT|os.O_EXCL|os.O_NOFOLLOW,0o600)
    with os.fdopen(fd,"wb") as handle:
        handle.write(data)
        handle.flush()
    print(json.dumps({"status":report["status"],"report_sha256":sha(data),"report_bytes":len(data),
                      "project_count":report["project_count"],"analyzer_count":report["analyzer_count"],
                      "holds":report["structural_holds"],"scope":report["scope"]},sort_keys=True))
    require(report["structural_holds"]==0,"Structural mismatch; read only sanitized report.")

if __name__=="__main__":
    try:
        main()
    except Hold as exc:
        print("SV223 STRUCTURE HOLD:",str(exc),file=sys.stderr)
        sys.exit(1)
    except Exception as exc:
        print("SV223 STRUCTURE HOLD (no raw input):",type(exc).__name__,file=sys.stderr)
        sys.exit(1)

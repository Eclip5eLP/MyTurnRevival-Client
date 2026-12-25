// Schemas of the lobby messages 9160-9169 (lobbies.ts); the same text is in content/lua/Lobby.lua.
import protobuf from 'protobufjs';
import { root } from './proto.ts';

const PROTO = `syntax = "proto3";
package Protocol;
message LobbyPlayer { int32 userId = 1; string name = 2; string avatarIcon = 3; string frameIcon = 4; int32 online = 5; int32 owner = 6;
  int32 level = 7; string rankIcon = 8; }
message LobbyTable { int32 a = 1; int32 b = 2; string aName = 3; string bName = 4; int32 state = 5; string aAvatar = 6; string aFrame = 7;
  string bAvatar = 8; string bFrame = 9; }
message LobbyLine { int32 userId = 1; string name = 2; string text = 3; int32 time = 4; int32 kind = 5; }
message LobbyFull { string code = 1; string name = 2; int32 mode = 3; int32 open = 4; int32 shared = 5; int32 max = 6;
  repeated LobbyPlayer players = 7; repeated LobbyTable tables = 8; }
message request9160 { }
message response9160 { string postId = 1; int32 postSecs = 2; int32 postStatus = 3; int32 postMode = 4; LobbyFull lobby = 5; repeated LobbyLine chat = 6;
  int32 userId = 7; }
message request9161 { string name = 1; int32 mode = 2; int32 open = 3; }
message response9161 { string err = 1; }
message request9162 { string code = 1; string postId = 2; }
message response9162 { string err = 1; }
message request9163 { }
message response9163 { string err = 1; }
message request9164 { int32 table = 1; int32 seat = 2; }
message response9164 { string err = 1; }
message request9165 { string text = 1; }
message response9165 { string err = 1; }
message request9166 { int32 action = 1; int32 userId = 2; string name = 3; int32 mode = 4; }
message response9166 { string err = 1; }
message request9167 { int32 on = 1; }
message response9167 { string err = 1; }
message response9168 { LobbyFull lobby = 1; string reason = 2; }
message response9169 { LobbyLine line = 1; }
`;
protobuf.parse(PROTO, root, { keepCase: true });
root.resolveAll();

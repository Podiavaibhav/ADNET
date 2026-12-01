USE [AdPilot];
GO
ALTER ROLE db_owner ADD MEMBER [adpilot_admin];
GO
PRINT 'adpilot_admin restored to db_owner';
GO
